using System.Text.Json.Serialization;

namespace AppButler.Core.Models;

public sealed class HistoryRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public OperationKind Operation { get; set; } = OperationKind.Update;
    public string AppId { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public string AppIconPath { get; set; } = string.Empty;
    public string FromVersion { get; set; } = string.Empty;
    public string ToVersion { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public InstallSourceKind SourceKind { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public UpdateOutcome Outcome { get; set; }
    public int? ExitCode { get; set; }
    public bool RebootRequired { get; set; }
    public string Error { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string Log { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long DownloadedBytes { get; set; }

    [JsonIgnore]
    public double DurationSeconds => Math.Max(0, (FinishedAt - StartedAt).TotalSeconds);
}
