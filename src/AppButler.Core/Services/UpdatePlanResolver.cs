using System.Net;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>Turns an available update into a concrete, actionable install plan.</summary>
public sealed class UpdatePlanResolver
{
    public const string DefaultManifestBaseUrl = "https://raw.githubusercontent.com/microsoft/winget-pkgs/master/manifests";

    private readonly HttpClient _http;
    private readonly string _manifestBaseUrl;

    public UpdatePlanResolver(HttpClient http, string manifestBaseUrl = DefaultManifestBaseUrl)
    {
        _http = http;
        _manifestBaseUrl = manifestBaseUrl.TrimEnd('/');
    }

    public string BuildManifestUrl(string packageId, string version)
    {
        var firstDot = packageId.IndexOf('.');
        if (firstDot <= 0 || firstDot >= packageId.Length - 1)
        {
            throw new ArgumentException("无效的 Winget 包标识符。", nameof(packageId));
        }

        var publisher = packageId[..firstDot];
        var package = packageId[(firstDot + 1)..];
        var segments = new[]
        {
            publisher[..1].ToLowerInvariant(),
            publisher,
            package,
            version,
            packageId + ".installer.yaml",
        };
        return _manifestBaseUrl + "/" + string.Join("/", segments.Select(Uri.EscapeDataString));
    }

    public async Task<UpdatePlan?> ResolveAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        if (app.UpdatePlan is { Mode: InstallMode.DirectDownload } official &&
            !string.IsNullOrWhiteSpace(official.InstallerUrl))
        {
            // Official probes normally supply a checksum. If one is missing, try to enrich it from
            // the matching Winget manifest, but never replace the official URL.
            if (string.IsNullOrWhiteSpace(official.Sha256) && !string.IsNullOrWhiteSpace(app.WingetId))
            {
                var manifestPlan = await TryResolveWingetManifestAsync(app, app.LatestVersion, cancellationToken).ConfigureAwait(false);
                if (manifestPlan is not null && UrlsMatch(manifestPlan.InstallerUrl, official.InstallerUrl))
                {
                    official.Sha256 = manifestPlan.Sha256;
                }
            }

            return official;
        }

        if (!string.IsNullOrWhiteSpace(app.WingetId) && VersionComparer.IsKnown(app.LatestVersion))
        {
            var manifestPlan = await TryResolveWingetManifestAsync(app, app.LatestVersion, cancellationToken).ConfigureAwait(false);
            if (manifestPlan is not null)
            {
                return manifestPlan;
            }
        }

        if (!string.IsNullOrWhiteSpace(app.WingetId))
        {
            return new UpdatePlan
            {
                Mode = InstallMode.WingetFallback,
                SourceKind = InstallSourceKind.WingetCli,
                SourceName = "Winget 自动更新",
                TargetVersion = app.LatestVersion,
                WingetId = app.WingetId,
                ProviderDetail = "由 Windows 程序包管理器下载官方安装包并静默升级。",
            };
        }

        return app.UpdatePlan?.Mode == InstallMode.DirectDownload ? app.UpdatePlan : null;
    }

    public async Task<UpdatePlan?> TryResolveWingetManifestAsync(
        InstalledApp app,
        string targetVersion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(app.WingetId) || !VersionComparer.IsKnown(targetVersion))
        {
            return null;
        }

        try
        {
            var url = BuildManifestUrl(app.WingetId, targetVersion);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"读取 Winget 清单失败（HTTP {(int)response.StatusCode}）：{app.WingetId} {targetVersion}");
                return null;
            }

            var yaml = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var manifest = WingetManifestParser.Parse(yaml);
            if (!string.IsNullOrWhiteSpace(manifest.PackageVersion) &&
                !VersionComparer.SameVersion(manifest.PackageVersion, targetVersion))
            {
                return null;
            }

            return WingetPlanBuilder.BuildPlan(manifest, app, targetVersion);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"解析 Winget 清单失败，将回退到 winget 自动升级（{app.WingetId}）：{ex.Message}");
            return null;
        }
    }

    private static bool UrlsMatch(string left, string right)
    {
        if (!Uri.TryCreate(left, UriKind.Absolute, out var a) || !Uri.TryCreate(right, UriKind.Absolute, out var b))
        {
            return false;
        }

        return string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(a.AbsolutePath.TrimEnd('/'), b.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal);
    }
}
