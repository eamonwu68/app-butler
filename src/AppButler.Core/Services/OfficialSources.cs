using System.Text.Json;
using System.Text.RegularExpressions;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class OfficialProbeResult
{
    public string LatestVersion { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string ReleaseNotesUrl { get; set; } = string.Empty;
    public UpdatePlan Plan { get; set; } = new();
}

public interface IOfficialUpdateSource
{
    string Id { get; }
    string SourceName { get; }
    bool AppliesTo(InstalledApp app);
    Task<OfficialProbeResult?> ProbeAsync(InstalledApp app, CancellationToken cancellationToken = default);
}

/// <summary>Uses the official Visual Studio Code update API (stable channel, x64).</summary>
public sealed class VsCodeOfficialSource : IOfficialUpdateSource
{
    private const string UserEndpoint = "https://update.code.visualstudio.com/api/update/win32-x64-user/stable/latest";
    private const string MachineEndpoint = "https://update.code.visualstudio.com/api/update/win32-x64/stable/latest";
    private const string InnoArguments =
        "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- " +
        "/mergetasks=!runcode,addcontextmenufiles,addcontextmenufolders,associatewithfiles,addtopath";

    private readonly HttpClient _http;

    public VsCodeOfficialSource(HttpClient http)
    {
        _http = http;
    }

    public string Id => "vscode-official";
    public string SourceName => "Visual Studio Code 官网更新接口";

    public bool AppliesTo(InstalledApp app)
    {
        var name = TextNormalizer.NormalizeName(app.Name);
        return name.Contains("visual studio code", StringComparison.Ordinal) &&
               !name.Contains("insiders", StringComparison.Ordinal) &&
               !app.Architecture.Equals("x86", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<OfficialProbeResult?> ProbeAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        var endpoint = app.IsMachineScope ? MachineEndpoint : UserEndpoint;
        using var response = await _http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var version = root.TryGetProperty("productVersion", out var pv) ? pv.GetString() ?? string.Empty : string.Empty;
        var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
        var sha = root.TryGetProperty("sha256hash", out var sh) ? sh.GetString() ?? string.Empty : string.Empty;
        if (!VersionComparer.IsKnown(version) || string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidDataException("VS Code 官方更新接口返回了无法识别的数据。");
        }

        return new OfficialProbeResult
        {
            LatestVersion = version,
            SourceName = SourceName,
            ReleaseNotesUrl = "https://code.visualstudio.com/updates",
            Plan = new UpdatePlan
            {
                Mode = InstallMode.DirectDownload,
                SourceKind = InstallSourceKind.Official,
                SourceName = SourceName,
                TargetVersion = version,
                InstallerUrl = url,
                Sha256 = sha.ToLowerInvariant(),
                InstallerType = "inno",
                Arguments = InnoArguments,
                Scope = app.Scope,
                Architecture = "x64",
                ProviderDetail = "安装包与 SHA-256 直接来自 Visual Studio Code 官方更新接口。",
            },
        };
    }
}

/// <summary>Base class for apps whose official Windows builds are published on their official GitHub repository.</summary>
public abstract class GitHubReleaseSource : IOfficialUpdateSource
{
    protected HttpClient Http { get; }

    protected GitHubReleaseSource(HttpClient http)
    {
        Http = http;
    }

    public abstract string Id { get; }
    public abstract string SourceName { get; }
    protected abstract string Repository { get; }
    protected abstract string DefaultArguments { get; }
    protected abstract string InstallerType { get; }
    protected abstract string ReleaseNotesUrl { get; }
    public abstract bool AppliesTo(InstalledApp app);
    protected abstract bool TryMatchAsset(JsonElement asset, string tagName, out string version, out string assetName);

    public async Task<OfficialProbeResult?> ProbeAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GitHub Releases API 返回 HTTP {(int)response.StatusCode}。");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var tagName = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() ?? string.Empty : string.Empty;
        var releasePage = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? string.Empty : string.Empty;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (!TryMatchAsset(asset, tagName, out var version, out _))
            {
                continue;
            }

            var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
            var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
            var size = asset.TryGetProperty("size", out var sizeElement) && sizeElement.TryGetInt64(out var parsedSize) ? parsedSize : (long?)null;
            var digest = asset.TryGetProperty("digest", out var digestElement) ? digestElement.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest["sha256:".Length..] : string.Empty;
            return new OfficialProbeResult
            {
                LatestVersion = version,
                SourceName = SourceName,
                ReleaseNotesUrl = string.IsNullOrWhiteSpace(releasePage) ? ReleaseNotesUrl : releasePage,
                Plan = new UpdatePlan
                {
                    Mode = InstallMode.DirectDownload,
                    SourceKind = InstallSourceKind.Official,
                    SourceName = SourceName,
                    TargetVersion = version,
                    InstallerUrl = url,
                    Sha256 = sha.ToLowerInvariant(),
                    SizeBytes = size,
                    InstallerType = InstallerType,
                    Arguments = DefaultArguments,
                    Architecture = "x64",
                    Scope = app.Scope,
                    ProviderDetail = $"安装包与摘要来自 {Repository} 官方仓库的最新 Release。",
                },
            };
        }

        return null;
    }
}

public sealed class GitForWindowsOfficialSource : GitHubReleaseSource
{
    private static readonly Regex AssetPattern = new(
        @"^Git-(?<version>\d+(?:\.\d+)+)-64-bit\.exe$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public GitForWindowsOfficialSource(HttpClient http) : base(http)
    {
    }

    public override string Id => "git-official";
    public override string SourceName => "Git for Windows 官方 GitHub 发布";
    protected override string Repository => "git-for-windows/git";
    protected override string DefaultArguments => "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
    protected override string InstallerType => "inno";
    protected override string ReleaseNotesUrl => "https://github.com/git-for-windows/git/releases";

    public override bool AppliesTo(InstalledApp app)
    {
        var name = TextNormalizer.NormalizeName(app.Name);
        return name is "git" or "git for windows" ||
               (name.StartsWith("git version", StringComparison.Ordinal) && name.Length > 0);
    }

    protected override bool TryMatchAsset(JsonElement asset, string tagName, out string version, out string assetName)
    {
        assetName = asset.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty;
        var match = AssetPattern.Match(assetName);
        version = match.Success ? match.Groups["version"].Value : string.Empty;
        return match.Success;
    }
}

public sealed class SevenZipOfficialSource : GitHubReleaseSource
{
    private static readonly Regex AssetPattern = new(
        @"^7z\d+-x64\.exe$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public SevenZipOfficialSource(HttpClient http) : base(http)
    {
    }

    public override string Id => "7zip-official";
    public override string SourceName => "7-Zip 官方 GitHub 发布";
    protected override string Repository => "ip7z/7zip";
    protected override string DefaultArguments => "/S";
    protected override string InstallerType => "exe";
    protected override string ReleaseNotesUrl => "https://github.com/ip7z/7zip/releases";

    public override bool AppliesTo(InstalledApp app)
    {
        var name = TextNormalizer.NormalizeName(app.Name);
        return name.Equals("7 zip", StringComparison.Ordinal) || name.StartsWith("7 zip ", StringComparison.Ordinal);
    }

    protected override bool TryMatchAsset(JsonElement asset, string tagName, out string version, out string assetName)
    {
        assetName = asset.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty;
        var match = AssetPattern.Match(assetName);
        version = string.Empty;
        if (match.Success)
        {
            version = Regex.Replace(tagName, @"^[vV]", string.Empty);
            var numeric = Regex.Match(version, @"\d+(?:\.\d+)*");
            version = numeric.Success ? numeric.Value : string.Empty;
        }

        return match.Success && version.Length > 0;
    }
}

public sealed class NotepadPlusPlusOfficialSource : GitHubReleaseSource
{
    private static readonly Regex AssetPattern = new(
        @"^npp\.(?<version>\d+(?:\.\d+)+)\.Installer\.x64\.exe$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public NotepadPlusPlusOfficialSource(HttpClient http) : base(http)
    {
    }

    public override string Id => "notepadpp-official";
    public override string SourceName => "Notepad++ 官方 GitHub 发布";
    protected override string Repository => "notepad-plus-plus/notepad-plus-plus";
    protected override string DefaultArguments => "/S";
    protected override string InstallerType => "nullsoft";
    protected override string ReleaseNotesUrl => "https://github.com/notepad-plus-plus/notepad-plus-plus/releases";

    public override bool AppliesTo(InstalledApp app)
    {
        var name = TextNormalizer.NormalizeName(app.Name);
        return name.StartsWith("notepad++", StringComparison.Ordinal);
    }

    protected override bool TryMatchAsset(JsonElement asset, string tagName, out string version, out string assetName)
    {
        assetName = asset.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty;
        var match = AssetPattern.Match(assetName);
        version = match.Success ? match.Groups["version"].Value : string.Empty;
        return match.Success;
    }
}

public static class OfficialSources
{
    public static IReadOnlyList<IOfficialUpdateSource> CreateDefault(HttpClient http) => new IOfficialUpdateSource[]
    {
        new VsCodeOfficialSource(http),
        new GitForWindowsOfficialSource(http),
        new SevenZipOfficialSource(http),
        new NotepadPlusPlusOfficialSource(http),
    };
}
