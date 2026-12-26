using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.ViewModels;

public sealed class HistoryItemViewModel : ObservableObject
{
    public HistoryItemViewModel(HistoryRecord model)
    {
        Model = model;
    }

    public HistoryRecord Model { get; }
    public bool IsUninstall => Model.Operation == OperationKind.Uninstall;
    public string DetailTitle => IsUninstall ? "卸载记录详情" : "更新记录详情";

    public string AppName => Model.AppName;
    public string IconPath => Model.AppIconPath;
    public string Initial => AppItemViewModel.InitialLetter(Model.AppName);
    public string FromDisplay => AppItemViewModel.DisplayVersion(Model.FromVersion);
    public string FromCaption => IsUninstall ? "卸载前版本" : "更新前";
    public string ToCaption => IsUninstall ? "操作结果" : "更新后";
    public string ToDisplay => IsUninstall
        ? (Model.Outcome is UpdateOutcome.Success or UpdateOutcome.Warning ? "已卸载" : "未卸载")
        : AppItemViewModel.DisplayVersion(Model.ToVersion);
    public string ToForeground => IsUninstall && Model.Outcome is not (UpdateOutcome.Success or UpdateOutcome.Warning)
        ? "#C0392B"
        : "#0B8F5C";
    public string VersionPair => IsUninstall ? $"卸载前 {FromDisplay}" : $"{FromDisplay}  →  {ToDisplay}";
    public string TimeDisplay => Model.StartedAt.ToString("yyyy-MM-dd HH:mm");
    public string TimeShort => Model.StartedAt.ToString("HH:mm");
    public string DateDisplay => Model.StartedAt.ToString("yyyy年M月d日");
    public string FullTimeDisplay => $"{Model.StartedAt:yyyy-MM-dd HH:mm:ss}  →  {Model.FinishedAt:HH:mm:ss}";
    public string DurationDisplay => Model.DurationSeconds < 60
        ? $"{Model.DurationSeconds:F1} 秒"
        : $"{Model.DurationSeconds / 60.0:F1} 分钟";

    public string OutcomeText => IsUninstall
        ? Model.Outcome switch
        {
            UpdateOutcome.Success => "卸载成功",
            UpdateOutcome.Warning => "卸载完成 · 请核对",
            UpdateOutcome.Failed => "卸载失败",
            UpdateOutcome.Cancelled => "已取消",
            _ => "已记录",
        }
        : Model.Outcome switch
        {
            UpdateOutcome.Success => "更新成功",
            UpdateOutcome.Warning => "已完成 · 请核对",
            UpdateOutcome.Failed => "更新失败",
            UpdateOutcome.Cancelled => "已取消",
            _ => "已记录",
        };

    public string OutcomeGlyph => Model.Outcome switch
    {
        UpdateOutcome.Success => IsUninstall ? "\uE74D" : "\uE73E",
        UpdateOutcome.Warning => "\uE7BA",
        UpdateOutcome.Failed => "\uE783",
        UpdateOutcome.Cancelled => "\uE711",
        _ => "\uE946",
    };

    public string OutcomeForeground => Model.Outcome switch
    {
        UpdateOutcome.Success => "#0B8F5C",
        UpdateOutcome.Warning => "#B45309",
        UpdateOutcome.Failed => "#C0392B",
        UpdateOutcome.Cancelled => "#64748B",
        _ => "#64748B",
    };

    public string OutcomeBackground => Model.Outcome switch
    {
        UpdateOutcome.Success => "#E4F7EE",
        UpdateOutcome.Warning => "#FFF4DE",
        UpdateOutcome.Failed => "#FDECEC",
        UpdateOutcome.Cancelled => "#EEF2F0",
        _ => "#EEF2F0",
    };

    public string OutcomeSoftForeground => Model.Outcome switch
    {
        UpdateOutcome.Success => "#0B8F5C",
        UpdateOutcome.Warning => "#B45309",
        UpdateOutcome.Failed => "#C0392B",
        _ => "#64748B",
    };

    public string SourceShort => Model.SourceKind switch
    {
        InstallSourceKind.Official => "官网直连",
        InstallSourceKind.CustomWeb => "网页嗅探",
        InstallSourceKind.WingetManifest => "Winget 清单",
        InstallSourceKind.WingetCli => "Winget 自动更新",
        InstallSourceKind.SystemUninstaller => "静默卸载器",
        _ => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName,
    };

    public string SourceName => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName;
    public string SourceDetail => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName;
    public string SourceCaption => IsUninstall ? "执行方式" : "更新源";
    public string ExitCodeDisplay => Model.ExitCode.HasValue ? Model.ExitCode.Value.ToString() : "—";
    public string DownloadSizeDisplay => Model.DownloadedBytes > 0 ? AppItemViewModel.FormatBytes(Model.DownloadedBytes) : "—";
    public string DownloadUrlDisplay => string.IsNullOrWhiteSpace(Model.DownloadUrl) ? "未直连下载（由 winget 执行）" : Model.DownloadUrl;
    public string Sha256Display => string.IsNullOrWhiteSpace(Model.Sha256) ? "—" : Model.Sha256;
    public string ErrorDisplay => string.IsNullOrWhiteSpace(Model.Error) ? "无" : Model.Error;
    public string NoteDisplay => string.IsNullOrWhiteSpace(Model.Note) ? "无" : Model.Note;
    public bool HasError => !string.IsNullOrWhiteSpace(Model.Error);
    public bool HasNote => !string.IsNullOrWhiteSpace(Model.Note);
    public bool HasLog => !string.IsNullOrWhiteSpace(Model.Log);
    public bool HasDownloadUrl => !string.IsNullOrWhiteSpace(Model.DownloadUrl);
    public bool ShowArtifactDetails => !IsUninstall;
    public string ArtifactBadgeText => IsUninstall ? "系统卸载器" : $"下载 {DownloadSizeDisplay}";
    public string LogTitle => IsUninstall ? "操作日志" : "更新日志";
    public string RebootDisplay => Model.RebootRequired ? "需要重启" : "不需要";
    public string LogText => string.IsNullOrWhiteSpace(Model.Log) ? "没有额外日志。" : Model.Log;
    public string SummaryLine => $"{VersionPair}  ·  {SourceShort}";
}
