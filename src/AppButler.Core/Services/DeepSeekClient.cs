using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed record AiOptions(bool Enabled, string ApiKey, string BaseUrl, string Model)
{
    public bool IsUsable => Enabled && !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>Shared mutable holder so long-lived sniffers always see the latest user AI settings.</summary>
public sealed class AiOptionsProvider
{
    private volatile AiOptions _current = new(false, string.Empty, DeepSeekClient.DefaultBaseUrl, DeepSeekClient.DefaultModel);

    public AiOptions Current => _current;
    public void Update(AiOptions options) => _current = options;
}

public sealed class AiPageAnalysis
{
    public string LatestVersion { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string InstallerType { get; set; } = "auto";
    public double Confidence { get; set; }
    public string Evidence { get; set; } = string.Empty;
}

public sealed record PageLink(string Text, string Url);

/// <summary>Minimal OpenAI-compatible client for DeepSeek chat completions. The user supplies their own key.</summary>
public sealed class DeepSeekClient
{
    public const string DefaultBaseUrl = "https://api.deepseek.com";
    public const string DefaultModel = "deepseek-chat";
    private const string SystemPrompt =
        "You extract Windows desktop application release information from a web page. " +
        "Use ONLY the supplied page text and links. Never invent a version, download URL or checksum. " +
        "Reply with one JSON object and nothing else, with keys: " +
        "latestVersion (string|null; digits and dots only, e.g. 3.1.46), " +
        "downloadUrl (string|null; an absolute http/https URL to a direct Windows x64 .exe or .msi installer that appears in the supplied links or page content), " +
        "sha256 (string|null; only if a 64-hex checksum for that installer appears on the page), " +
        "installerType (inno|nullsoft|msi|burn|exe|auto), " +
        "confidence (number from 0 to 1), evidence (short plain-text quote or reason). " +
        "Never choose ZIP, portable, MSIX, APK, DMG, web pages, ad links, beta/alpha builds, uninstallers or updater-only stubs. " +
        "If the page does not clearly state both a production version and a direct installer link, use null for the uncertain field and lower the confidence.";

    private readonly HttpClient _http;

    public DeepSeekClient(HttpClient http)
    {
        _http = http;
    }

    public static Uri BuildEndpoint(string? baseUrl)
    {
        var text = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
        text = text.TrimEnd('/');
        if (!text.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            text += "/chat/completions";
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("DeepSeek API 地址无效，应为 http/https 地址。");
        }

        return uri;
    }

    public async Task<AiPageAnalysis?> AnalyzePageAsync(
        string appName,
        string installedVersion,
        string publisher,
        string pageUrl,
        string pageTitle,
        string pageText,
        IReadOnlyList<PageLink> links,
        AiOptions options,
        CancellationToken cancellationToken = default)
    {
        if (!options.IsUsable)
        {
            return null;
        }

        var context = new StringBuilder();
        context.AppendLine("Application: " + appName);
        context.AppendLine("Publisher: " + publisher);
        context.AppendLine("Installed version: " + (string.IsNullOrWhiteSpace(installedVersion) ? "unknown" : installedVersion));
        context.AppendLine("Page URL: " + pageUrl);
        context.AppendLine("Page title: " + pageTitle);
        context.AppendLine("Visible page text (truncated):");
        context.AppendLine(pageText.Length > 9000 ? pageText[..9000] : pageText);
        context.AppendLine();
        context.AppendLine("Links (anchor text | absolute URL):");
        foreach (var link in links.Take(90))
        {
            context.AppendLine("- " + link.Text + " | " + link.Url);
        }

        var content = await SendChatAsync(options, SystemPrompt, context.ToString(), jsonMode: true, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidOperationException("DeepSeek 返回了空内容。");
        }

        var json = ExtractJsonObject(content);
        if (json is null)
        {
            throw new InvalidOperationException("DeepSeek 返回的内容不是有效 JSON。");
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var version = (ReadString(root, "latestVersion", "version") ?? string.Empty).Trim();
        version = Regex.Replace(version, @"^[vV](?=\d)", string.Empty);
        if (!Regex.IsMatch(version, @"^\d+(?:\.\d+){1,3}$"))
        {
            version = string.Empty;
        }

        var url = (ReadString(root, "downloadUrl", "url", "installerUrl") ?? string.Empty).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            url = string.Empty;
        }
        else
        {
            url = parsed.AbsoluteUri;
        }

        var sha = (ReadString(root, "sha256", "sha256Hash", "checksum") ?? string.Empty).Trim().ToLowerInvariant();
        if (!Regex.IsMatch(sha, @"^[0-9a-f]{64}$"))
        {
            sha = string.Empty;
        }

        var installerType = (ReadString(root, "installerType", "installer", "type") ?? "auto").Trim().ToLowerInvariant();
        if (installerType is not ("inno" or "nullsoft" or "msi" or "burn" or "auto"))
        {
            installerType = "auto";
        }

        var confidence = ReadDouble(root, "confidence");
        if (confidence > 1 && confidence <= 100)
        {
            confidence /= 100.0;
        }

        return new AiPageAnalysis
        {
            LatestVersion = version,
            DownloadUrl = url,
            Sha256 = sha,
            InstallerType = installerType,
            Confidence = Math.Clamp(confidence, 0, 1),
            Evidence = (ReadString(root, "evidence", "reason", "notes") ?? string.Empty).Trim(),
        };
    }

    public async Task<string> TestConnectionAsync(AiOptions options, CancellationToken cancellationToken = default)
    {
        if (!options.IsUsable)
        {
            throw new InvalidOperationException("请先填写 DeepSeek API Key 并启用 AI 辅助。");
        }

        var reply = await SendChatAsync(options, "You are a connectivity test.", "Reply with OK only.", jsonMode: false, cancellationToken).ConfigureAwait(false);
        return reply.Trim();
    }

    private async Task<string> SendChatAsync(
        AiOptions options,
        string systemPrompt,
        string userPrompt,
        bool jsonMode,
        CancellationToken cancellationToken)
    {
        var endpoint = BuildEndpoint(options.BaseUrl);
        var model = string.IsNullOrWhiteSpace(options.Model) ? DefaultModel : options.Model.Trim();
        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
            ["temperature"] = 0,
            ["stream"] = false,
        };
        if (jsonMode)
        {
            payload["response_format"] = new { type = "json_object" };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                var reason = code switch
                {
                    401 => "API Key 无效或已过期",
                    402 => "账户额度不足",
                    403 => "没有访问该模型的权限",
                    429 => "请求过于频繁或额度不足",
                    _ => "服务返回错误",
                };
                throw new InvalidOperationException($"DeepSeek 接口：{reason}（HTTP {code}）。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            if (document.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var message) &&
                message.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String)
            {
                return content.GetString() ?? string.Empty;
            }

            throw new InvalidOperationException("DeepSeek 返回了无法识别的响应结构。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("DeepSeek 接口请求超时，请检查网络或稍后重试。");
        }
    }

    private static string? ExtractJsonObject(string content)
    {
        var text = content.Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0)
            {
                text = text[(firstNewline + 1)..];
            }

            var fence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (fence >= 0)
            {
                text = text[..fence];
            }
        }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static string? ReadString(JsonElement root, params string[] names)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (names.Any(n => n.Equals(property.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetRawText(),
                    _ => null,
                };
            }
        }

        return null;
    }

    private static double ReadDouble(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!name.Equals(property.Name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out var number))
            {
                return number;
            }

            if (property.Value.ValueKind == JsonValueKind.String &&
                double.TryParse(property.Value.GetString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return 0;
    }
}
