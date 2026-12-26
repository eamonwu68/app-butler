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

    public string AppName => Model.AppName;
    public string IconPath => Model.AppIconPath;
    public string Initial => AppItemViewModel.InitialLetter(Model.AppName);
    public string FromDisplay => AppItemViewModel.DisplayVersion(Model.FromVersion);
    public string ToDisplay => AppItemViewModel.DisplayVersion(Model.ToVersion);
    public string VersionPair => $"{FromDisplay}  →  {ToDisplay}";
    public string TimeDisplay => Model.StartedAt.ToString("yyyy-MM-dd HH:mm");
    public string TimeShort => Model.StartedAt.ToString("HH:mm");
    public string DateDisplay => Model.StartedAt.ToString("yyyy年M月d日");
    public string FullTimeDisplay => $"{Model.StartedAt:yyyy-MM-dd HH:mm:ss}  →  {Model.FinishedAt:HH:mm:ss}";
    public string DurationDisplay => Model.DurationSeconds < 60
        ? $"{Model.DurationSeconds:F1} 秒"
        : $"{Model.DurationSeconds / 60.0:F1} 分钟";

    public string OutcomeText => Model.Outcome switch
    {
        UpdateOutcome.Success => "更新成功",
        UpdateOutcome.Warning => "已完成 · 请核对",
        UpdateOutcome.Failed => "更新失败",
        UpdateOutcome.Cancelled => "已取消",
        _ => "已记录",
    };

    public string OutcomeGlyph => Model.Outcome switch
    {
        UpdateOutcome.Success => "\uE73E",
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
        InstallSourceKind.WingetManifest => "Winget 清单",
        InstallSourceKind.WingetCli => "Winget 自动更新",
        _ => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName,
    };

    public string SourceName => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName;
    public string SourceDetail => string.IsNullOrWhiteSpace(Model.SourceName) ? "—" : Model.SourceName;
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
    public string RebootDisplay => Model.RebootRequired ? "需要重启" : "不需要";
    public string LogText => string.IsNullOrWhiteSpace(Model.Log) ? "没有额外日志。" : Model.Log;
    public string SummaryLine => $"{VersionPair}  ·  {SourceShort}";
}
