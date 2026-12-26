using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>
/// Reads a user-bound official web page and extracts the latest Windows version and a direct installer URL.
/// Rule-based parsing is always attempted; when the user enables a DeepSeek-compatible API, the model refines
/// the extraction. AI output is validated against links that actually appear on the fetched page.
/// </summary>
public sealed class WebPageSniffer
{
    private static readonly Regex TitleRegex = new(@"<title\b[^>]*>(?<t>.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex LinkRegex = new(
        @"<a\b[^>]*?\bhref\s*=\s*(?:""(?<u>[^""]*)""|'(?<u>[^']*)'|(?<u>[^\s>]+))[^>]*>(?<t>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex VersionToken = new(@"(?<![\d.])(?<v>\d+(?:\.\d+){1,3})(?![\d.])", RegexOptions.Compiled);
    private static readonly Regex LabeledVersion = new(
        @"(?i)(?:最新版本|最新版|当前版本|版本号|软件版本|latest\s+version|current\s+version|new\s+version|version)\s*[:：]?\s*(?:v(?:ersion)?\s*)?(?<v>\d+(?:\.\d+){1,3})",
        RegexOptions.Compiled);
    private static readonly Regex MetaVersion = new(
        @"<meta\b[^>]*?(?:name|property)\s*=\s*[""'](?:softwareVersion|version|og:title)[""'][^>]*?content\s*=\s*[""'](?<v>[^""']+)[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex JsonLdVersion = new(
        @"""softwareVersion""\s*:\s*""(?<v>[^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Sha256Regex = new(@"(?<![0-9a-fA-F])[0-9a-fA-F]{64}(?![0-9a-fA-F])", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly DeepSeekClient _ai;
    private readonly Func<AiOptions> _aiOptions;

    public WebPageSniffer(HttpClient http, DeepSeekClient ai, Func<AiOptions> aiOptions)
    {
        _http = http;
        _ai = ai;
        _aiOptions = aiOptions;
    }

    public static string BuildBingSearchUrl(string appName) =>
        "https://www.bing.com/search?q=" + Uri.EscapeDataString($"{appName} 官网 下载 Windows");

    public async Task<WebProbeResult?> ProbeAsync(
        InstalledApp app,
        CustomWebSource source,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await ProbeCoreAsync(app, source, progress, cancellationToken).ConfigureAwait(false);
            if (result is null || !VersionComparer.IsKnown(result.LatestVersion) || string.IsNullOrWhiteSpace(result.DownloadUrl))
            {
                throw new InvalidOperationException("已读取官网页面，但未能可靠识别最新版本和安装包链接。该页面可能依赖 JavaScript 渲染，或下载入口不在页面 HTML 中。");
            }

            source.LatestVersion = result.LatestVersion;
            source.DownloadUrl = result.DownloadUrl;
            source.Sha256 = result.Sha256;
            source.InstallerType = result.InstallerType;
            source.Confidence = result.Confidence;
            source.ExtractMethod = result.ExtractMethod;
            source.Evidence = result.Evidence;
            source.LastError = string.Empty;
            source.LastCheckedAt = DateTimeOffset.Now;
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var message = ex is OperationCanceledException ? "读取官网页面超时。" : ex.Message;
            source.LastError = message;
            source.LastCheckedAt = DateTimeOffset.Now;
            throw new InvalidOperationException(message);
        }
    }

    private async Task<WebProbeResult?> ProbeCoreAsync(
        InstalledApp app,
        CustomWebSource source,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(source.PageUrl, UriKind.Absolute, out var pageUri) ||
            (pageUri.Scheme != Uri.UriSchemeHttps && pageUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("官网地址无效，仅支持 http/https 地址。");
        }

        progress?.Report("正在读取官网页面…");
        using var request = new HttpRequestMessage(HttpMethod.Get, pageUri);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xhtml+xml", 0.9));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.5));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"官网页面返回 HTTP {(int)response.StatusCode}。");
        }

        var html = await ReadPageAsync(response, timeout.Token).ConfigureAwait(false);
        if (html.Length > 2_500_000)
        {
            html = html[..2_500_000];
        }

        var title = ExtractTitle(html);
        var text = ExtractText(html);
        var links = ExtractLinks(html, pageUri);
        var deterministic = ExtractDeterministic(pageUri, html, text, links);
        var chosen = deterministic;
        var methods = new List<string>();
        if (deterministic is not null)
        {
            methods.Add("规则解析");
        }

        string? aiError = null;
        var options = _aiOptions();
        if (options.IsUsable)
        {
            progress?.Report("正在调用 DeepSeek 分析页面…");
            try
            {
                var analysis = await _ai.AnalyzePageAsync(
                    app.Name, app.InstalledVersion, app.Publisher, source.PageUrl, title, text, links, options, cancellationToken).ConfigureAwait(false);
                if (analysis is not null)
                {
                    var aiResult = ValidateAiAnalysis(analysis, pageUri, links, html);
                    if (aiResult is not null)
                    {
                        chosen = ChooseResult(aiResult, deterministic);
                        methods.Clear();
                        methods.Add(aiResult.DownloadUrl.Length > 0 && aiResult.LatestVersion.Length > 0 ? "DeepSeek 分析" : "DeepSeek + 规则解析");
                        if (aiResult.Sha256.Length > 0 && !html.Contains(aiResult.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            aiResult.Sha256 = deterministic?.Sha256 ?? string.Empty;
                        }
                    }
                    else
                    {
                        aiError = "DeepSeek 返回的版本或下载地址不在当前页面中，已忽略。";
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                aiError = ex.Message;
                Log.Warn($"DeepSeek 页面分析失败（{app.Name}）：{ex.Message}");
            }
        }

        if (chosen is null)
        {
            if (aiError is not null)
            {
                throw new InvalidOperationException("规则解析未找到可靠的版本/下载链接；DeepSeek 分析也未成功：" + aiError);
            }

            return null;
        }

        if (string.IsNullOrEmpty(chosen.LatestVersion) || string.IsNullOrEmpty(chosen.DownloadUrl))
        {
            throw new InvalidOperationException(string.IsNullOrEmpty(chosen.LatestVersion)
                ? "官网页面中未能识别出最新版本号。"
                : "官网页面中未能识别出具体的 Windows 安装包下载链接。");
        }

        chosen.ExtractMethod = methods.Count > 0 ? string.Join(" + ", methods.Distinct()) : chosen.ExtractMethod;
        if (aiError is not null && chosen.ExtractMethod.Contains("规则解析", StringComparison.Ordinal))
        {
            chosen.Evidence = string.IsNullOrWhiteSpace(chosen.Evidence)
                ? "AI 分析未成功，使用规则解析结果。"
                : chosen.Evidence;
        }

        return chosen;
    }

    private static WebProbeResult? ChooseResult(WebProbeResult ai, WebProbeResult? deterministic)
    {
        if (ai.Confidence >= Math.Max(0.5, deterministic?.Confidence ?? 0) ||
            deterministic is null ||
            ai.LatestVersion.Length > 0 && deterministic.LatestVersion.Length == 0 ||
            ai.DownloadUrl.Length > 0 && deterministic.DownloadUrl.Length == 0)
        {
            if (ai.LatestVersion.Length == 0 && deterministic is not null)
            {
                ai.LatestVersion = deterministic.LatestVersion;
            }

            if (ai.DownloadUrl.Length == 0 && deterministic is not null)
            {
                ai.DownloadUrl = deterministic.DownloadUrl;
            }

            if (ai.Sha256.Length == 0 && deterministic is not null)
            {
                ai.Sha256 = deterministic.Sha256;
            }

            if (string.Equals(ai.InstallerType, "auto", StringComparison.OrdinalIgnoreCase) && deterministic is not null)
            {
                ai.InstallerType = deterministic.InstallerType;
            }

            if (ai.Confidence < 0.5)
            {
                ai.Confidence = Math.Max(ai.Confidence, deterministic?.Confidence ?? 0);
            }

            return ai;
        }

        return deterministic;
    }

    private static WebProbeResult? ValidateAiAnalysis(AiPageAnalysis analysis, Uri pageUri, IReadOnlyList<PageLink> links, string html)
    {
        var version = analysis.LatestVersion.Trim();
        if (version.Length > 0 && !Regex.IsMatch(version, @"^\d+(?:\.\d+){1,3}$"))
        {
            version = string.Empty;
        }

        var url = string.Empty;
        if (!string.IsNullOrWhiteSpace(analysis.DownloadUrl))
        {
            if (Uri.TryCreate(pageUri, analysis.DownloadUrl, out var absolute) &&
                (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp) &&
                IsDirectInstallerUrl(absolute) &&
                IsGroundedOnPage(absolute, links, html))
            {
                url = absolute.AbsoluteUri;
            }
            else
            {
                // An AI-supplied link that does not exist on the fetched page is treated as a hallucination
                // and rejects the whole AI result; deterministic page-grounded parsing may still be used.
                return null;
            }
        }

        if (version.Length == 0 && url.Length == 0)
        {
            return null;
        }

        var type = analysis.InstallerType.ToLowerInvariant();
        if (type is not ("inno" or "nullsoft" or "msi" or "burn" or "auto"))
        {
            type = "auto";
        }

        if (url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            type = "msi";
        }
        else if (type == "msi")
        {
            type = "auto";
        }

        return new WebProbeResult
        {
            LatestVersion = version,
            DownloadUrl = url,
            Sha256 = analysis.Sha256,
            InstallerType = type,
            Confidence = analysis.Confidence,
            Evidence = string.IsNullOrWhiteSpace(analysis.Evidence) ? "DeepSeek 页面分析结果" : Truncate(analysis.Evidence.Trim(), 220),
        };
    }

    private static WebProbeResult? ExtractDeterministic(Uri pageUri, string html, string text, IReadOnlyList<PageLink> links)
    {
        var installerLinks = new List<(PageLink Link, string Version, int Score)>();
        foreach (var link in links)
        {
            if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) || !IsDirectInstallerUrl(uri))
            {
                continue;
            }

            var fileName = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath)).ToLowerInvariant();
            if (fileName.Contains("unins") || fileName.Contains("uninstall") || fileName.Contains("portable") ||
                fileName.Contains("arm64") || fileName.Contains("aarch64"))
            {
                continue;
            }

            var haystack = Uri.UnescapeDataString(uri.AbsolutePath) + " " + link.Text;
            var linkVersion = HighestVersion(haystack, requireTwoParts: true);
            var score = 50;
            haystack = haystack.ToLowerInvariant();
            if (haystack.Contains("x64") || haystack.Contains("64-bit") || haystack.Contains("64bit") || haystack.Contains("win64") || haystack.Contains("amd64"))
            {
                score += 16;
            }

            if (haystack.Contains("x86") || haystack.Contains("32-bit") || haystack.Contains("win32"))
            {
                score -= 12;
            }

            if (haystack.Contains("download") || haystack.Contains("下载") || haystack.Contains("setup") || haystack.Contains("install"))
            {
                score += 12;
            }

            if (haystack.Contains("beta") || haystack.Contains("alpha") || haystack.Contains("preview") || haystack.Contains("insider") || haystack.Contains("rc"))
            {
                score -= 18;
            }

            if (haystack.Contains("webinstall") || haystack.Contains("updater") || haystack.Contains("update-helper") || haystack.Contains("online"))
            {
                score -= 28;
            }

            if (hashContains(link.Text, "download") || hashContains(link.Text, "下载"))
            {
                score += 8;
            }

            installerLinks.Add((link, linkVersion, score));
        }

        if (installerLinks.Count == 0)
        {
            return null;
        }

        var pageVersion = HighestVersion(text, requireTwoParts: true, labeledOnly: true);
        var bestVersion = pageVersion;
        foreach (var candidate in installerLinks.Where(l => l.Version.Length > 0))
        {
            if (bestVersion.Length == 0 || VersionComparer.Compare(candidate.Version, bestVersion) > 0)
            {
                bestVersion = candidate.Version;
            }
        }

        if (bestVersion.Length == 0)
        {
            return null;
        }

        var finalists = installerLinks
            .Where(l => l.Version.Length == 0 || VersionComparer.SameVersion(l.Version, bestVersion))
            .OrderByDescending(l => l.Score)
            .ThenBy(l => l.Link.Url.Length)
            .ToList();
        if (finalists.Count == 0)
        {
            return null;
        }

        var selected = finalists[0];
        if (selected.Version.Length == 0 && pageVersion.Length > 0 && finalists.Any(l => l.Version.Length > 0))
        {
            return null;
        }

        var selectedUri = new Uri(selected.Link.Url);
        var sha = string.Empty;
        var shaMatch = Sha256Regex.Match(html);
        if (shaMatch.Success)
        {
            sha = shaMatch.Value.ToLowerInvariant();
        }

        var confidence = 0.62;
        if (selected.Version.Length > 0 && VersionComparer.SameVersion(selected.Version, bestVersion)) confidence += 0.12;
        if (selected.Score >= 86) confidence += 0.06;
        if (pageVersion.Length > 0 && VersionComparer.SameVersion(pageVersion, bestVersion)) confidence += 0.06;
        confidence = Math.Min(0.9, confidence);

        return new WebProbeResult
        {
            LatestVersion = bestVersion,
            DownloadUrl = selectedUri.AbsoluteUri,
            Sha256 = sha,
            InstallerType = selectedUri.AbsolutePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? "msi" : "auto",
            Confidence = Math.Round(confidence, 2),
            Evidence = $"规则解析：页面链接「{Truncate(selected.Link.Text, 80)}」指向 {Path.GetFileName(Uri.UnescapeDataString(selectedUri.AbsolutePath))}，版本 {bestVersion}",
        };
    }

    private static bool hashContains(string text, string needle) => text.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static string HighestVersion(string text, bool requireTwoParts, bool labeledOnly = false)
    {
        var candidates = new List<string>();
        if (labeledOnly)
        {
            foreach (Match match in LabeledVersion.Matches(text))
            {
                candidates.Add(match.Groups["v"].Value);
            }

            foreach (Match match in JsonLdVersion.Matches(text))
            {
                candidates.Add(match.Groups["v"].Value);
            }
        }
        else
        {
            foreach (Match match in VersionToken.Matches(text))
            {
                candidates.Add(match.Groups["v"].Value);
            }
        }

        string? best = null;
        foreach (var raw in candidates)
        {
            var value = raw.Trim().TrimStart('v', 'V');
            if (!Regex.IsMatch(value, @"^\d+(?:\.\d+){1,3}$"))
            {
                continue;
            }

            var parts = value.Split('.');
            if (parts.Length < (requireTwoParts ? 2 : 1) || parts.Any(p => p.Length > 6))
            {
                continue;
            }

            if (long.TryParse(parts[0], out var major) && (major == 0 || major > 9999))
            {
                continue;
            }

            if (best is null || VersionComparer.Compare(value, best) > 0)
            {
                best = value;
            }
        }

        return best ?? string.Empty;
    }

    private static bool IsDirectInstallerUrl(Uri uri)
    {
        var path = uri.AbsolutePath;
        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGroundedOnPage(Uri candidate, IReadOnlyList<PageLink> links, string html)
    {
        var target = candidate.GetLeftPart(UriPartial.Path).TrimEnd('/');
        foreach (var link in links)
        {
            if (Uri.TryCreate(link.Url, UriKind.Absolute, out var linked) &&
                string.Equals(linked.GetLeftPart(UriPartial.Path).TrimEnd('/'), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var decoded = WebUtility.HtmlDecode(html);
        var raw = candidate.AbsoluteUri;
        return decoded.Contains(raw, StringComparison.OrdinalIgnoreCase) ||
               html.Contains(raw, StringComparison.OrdinalIgnoreCase) ||
               decoded.Contains(WebUtility.HtmlEncode(raw), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadPageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[65536];
        var total = 0;
        while (total < 2_600_000)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, 2_600_000 - total)), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            memory.Write(buffer, 0, read);
            total += read;
        }

        var bytes = memory.ToArray();
        var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"', ' ');
        var encoding = Encoding.UTF8;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                encoding = Encoding.GetEncoding(charset);
            }
            catch
            {
                encoding = Encoding.UTF8;
            }
        }

        return encoding.GetString(bytes);
    }

    private static string ExtractTitle(string html)
    {
        var match = TitleRegex.Match(html);
        return match.Success ? Whitespace.Replace(WebUtility.HtmlDecode(Regex.Replace(match.Groups["t"].Value, @"<[^>]+>", " ")), " ").Trim() : string.Empty;
    }

    private static string ExtractText(string html)
    {
        var withoutBlocks = Regex.Replace(html, @"<(script|style|noscript|svg|template)\b[^>]*>.*?</\1\s*>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var withBreaks = Regex.Replace(withoutBlocks, @"<(?:br|/p|/div|/li|/tr|/h[1-6]|/section|/article)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        var text = WebUtility.HtmlDecode(Regex.Replace(withBreaks, @"<[^>]+>", " "));
        text = Regex.Replace(text, @"[ \t\f\v]+", " ");
        text = Regex.Replace(text, @"\s*\n\s*", "\n");
        return text.Trim();
    }

    private static List<PageLink> ExtractLinks(string html, Uri pageUri)
    {
        var result = new List<PageLink>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in LinkRegex.Matches(html))
        {
            var href = WebUtility.HtmlDecode(match.Groups["u"].Value.Trim());
            if (href.Length == 0 || href.StartsWith("#", StringComparison.Ordinal) ||
                href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(pageUri, href, out var absolute) ||
                (absolute.Scheme != Uri.UriSchemeHttps && absolute.Scheme != Uri.UriSchemeHttp))
            {
                continue;
            }

            var text = Whitespace.Replace(WebUtility.HtmlDecode(Regex.Replace(match.Groups["t"].Value, @"<[^>]+>", " ")), " ").Trim();
            if (text.Length > 140)
            {
                text = text[..140];
            }

            var withoutFragment = absolute.GetLeftPart(UriPartial.Query);
            if (seen.Add(withoutFragment))
            {
                result.Add(new PageLink(text, absolute.AbsoluteUri));
            }

            if (result.Count >= 160)
            {
                break;
            }
        }

        return result;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
