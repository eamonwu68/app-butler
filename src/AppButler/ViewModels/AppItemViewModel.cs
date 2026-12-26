using System.IO;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.ViewModels;

public sealed class AppItemViewModel : ObservableObject
{
    public AppItemViewModel(InstalledApp model, bool hasBeenChecked, bool isExcluded = false)
    {
        Model = model;
        HasBeenChecked = hasBeenChecked;
        IsExcluded = isExcluded && model.HasUpdate;
        VersionGap = model.HasUpdate
            ? AppButler.Core.Utilities.VersionGap.Compute(model.InstalledVersion, model.LatestVersion)
            : AppButler.Core.Utilities.VersionGap.None;
    }

    public InstalledApp Model { get; }
    public bool HasBeenChecked { get; }
    public bool IsExcluded { get; }
    public AppButler.Core.Utilities.VersionGap VersionGap { get; }
    public string GapBadgeText => HasUpdate ? VersionGap.BadgeText : string.Empty;
    public bool HasExcludedUpdate => HasUpdate && IsExcluded;
    public bool CanExclude => HasUpdate;
    public string ExclusionActionText => IsExcluded ? "恢复更新" : "排除更新";

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string IconPath => Model.IconPath;
    public string Initial => InitialLetter(Name);
    public string PublisherDisplay => string.IsNullOrWhiteSpace(Model.Publisher) ? "未知发布者" : Model.Publisher;
    public string InstalledVersionDisplay => DisplayVersion(Model.InstalledVersion);
    public string LatestVersionDisplay => Model.HasUpdate
        ? DisplayVersion(Model.LatestVersion)
        : Model.UpdateState == UpdateState.UpToDate ? InstalledVersionDisplay : "—";
    public string VersionPair => $"{InstalledVersionDisplay}  →  {LatestVersionDisplay}";
    public string UpdateSummary => VersionPair;
    public bool HasUpdate => Model.HasUpdate;
    public string ReleaseNotesUrl => Model.ReleaseNotesUrl;
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(Model.ReleaseNotesUrl);

    public string StatusText => HasExcludedUpdate
        ? "已忽略"
        : Model.UpdateState switch
        {
            UpdateState.Available => "可更新",
            UpdateState.UpToDate => "已是最新",
            _ => HasBeenChecked ? "暂无更新源" : "待检查",
        };

    public string StatusBackground => HasExcludedUpdate
        ? "#FFF4DE"
        : Model.UpdateState switch
        {
            UpdateState.Available => "#E4F7EE",
            UpdateState.UpToDate => "#EDF2EF",
            _ => "#F1F3F2",
        };

    public string StatusForeground => HasExcludedUpdate
        ? "#A16207"
        : Model.UpdateState switch
        {
            UpdateState.Available => "#0B8F5C",
            UpdateState.UpToDate => "#586C63",
            _ => "#84938C",
        };

    public string StatusDot => HasExcludedUpdate
        ? "#D9A13D"
        : Model.UpdateState switch
        {
            UpdateState.Available => "#17B978",
            UpdateState.UpToDate => "#78A491",
            _ => "#BCC8C2",
        };

    public string SourceShort => Model.SourceKind switch
    {
        InstallSourceKind.Official => "官网直连",
        InstallSourceKind.CustomWeb => "网页嗅探",
        InstallSourceKind.WingetManifest => "Winget 清单",
        InstallSourceKind.WingetCli => "Winget 自动更新",
        _ => "未覆盖",
    };

    public string SourceBackground => Model.SourceKind switch
    {
        InstallSourceKind.Official => "#E4F7EE",
        InstallSourceKind.CustomWeb => "#F0EBFF",
        InstallSourceKind.WingetManifest => "#EAF1FF",
        InstallSourceKind.WingetCli => "#EAF1FF",
        _ => "#F1F3F2",
    };

    public string SourceForeground => Model.SourceKind switch
    {
        InstallSourceKind.Official => "#0B8F5C",
        InstallSourceKind.CustomWeb => "#6D4FC7",
        InstallSourceKind.WingetManifest => "#315DBD",
        InstallSourceKind.WingetCli => "#315DBD",
        _ => "#7E8D86",
    };

    public string SourceName => Model.SourceName;
    public string SourceNameDisplay => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName;

    public string SourceTooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model.SourceName))
            {
                return "未在官网直连源、Winget 官方清单或已绑定的官网页面中找到匹配项。";
            }

            var detail = Model.UpdatePlan?.ProviderDetail;
            return string.IsNullOrWhiteSpace(detail) ? $"更新源：{Model.SourceName}" : $"更新源：{Model.SourceName}\n{detail}";
        }
    }

    public string SourceDetail => Model.SourceKind switch
    {
        InstallSourceKind.Official => "来自软件官方更新接口或官方 GitHub 发布页，安装包直接从官方地址下载。",
        InstallSourceKind.CustomWeb => "来自你绑定的官网页面，由规则解析或 DeepSeek 分析提取版本与下载地址；提供 SHA-256 时强制校验，否则安装前验证可信数字签名。",
        InstallSourceKind.WingetManifest => "通过 winget 社区官方清单核对版本；安装时优先读取对应版本的安装器清单，从厂商地址直接下载并静默安装。",
        InstallSourceKind.WingetCli => "通过 Windows 程序包管理器下载官方安装包并静默升级。",
        _ => "暂未找到可靠的自动更新源，应用管家不会对它执行任何自动更新操作。",
    };

    public bool CanOpenInstallFolder => !string.IsNullOrWhiteSpace(Model.InstallLocation) && Directory.Exists(Model.InstallLocation);
    public string InstallLocationDisplay => string.IsNullOrWhiteSpace(Model.InstallLocation) ? "未提供安装目录" : Model.InstallLocation;
    public string RegistryPathDisplay => string.IsNullOrWhiteSpace(Model.RegistryPath) ? "—" : Model.RegistryPath;
    public string ArchitectureDisplay => Model.Architecture switch
    {
        "x64" => "64 位 (x64)",
        "x86" => "32 位 (x86)",
        _ => "通用",
    };
    public string ScopeDisplay => Model.IsMachineScope ? "所有用户" : "当前用户";
    public string InstallDateDisplay => Model.InstallDate?.ToString("yyyy-MM-dd") ?? "未记录";
    public string SizeDisplay => Model.EstimatedSizeBytes is > 0 ? FormatBytes(Model.EstimatedSizeBytes.Value) : "未记录";
    public string InstallSourceDisplay => HasExcludedUpdate
        ? $"已忽略该应用的更新（可升级至 {DisplayVersion(Model.LatestVersion)}）"
        : Model.HasUpdate
            ? $"可升级至 {DisplayVersion(Model.LatestVersion)}"
            : Model.UpdateState == UpdateState.UpToDate ? "已是可获取的最新版本" : "尚无自动更新源";

    public string UpdateError => Model.UpdateError;
    public bool HasUpdateError => !string.IsNullOrWhiteSpace(Model.UpdateError);

    public static string DisplayVersion(string? version) =>
        string.IsNullOrWhiteSpace(version) ? "未知" : version.Trim();

    public static string InitialLetter(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "A";
        }

        foreach (var ch in name.Trim())
        {
            if (char.IsLetterOrDigit(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "A";
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        }

        if (bytes >= 1024L * 1024)
        {
            return $"{bytes / (1024.0 * 1024):F1} MB";
        }

        if (bytes >= 1024)
        {
            return $"{bytes / 1024.0:F0} KB";
        }

        return $"{bytes} B";
    }
}
