using System.Text.Json.Serialization;
using AppButler.Core.Utilities;

namespace AppButler.Core.Models;

/// <summary>One Win32 application discovered from the Windows "Apps &amp; features" registry.</summary>
public sealed class InstalledApp : InstalledAppLike
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string InstalledVersion { get; set; } = string.Empty;
    public string InstallLocation { get; set; } = string.Empty;
    public string UninstallString { get; set; } = string.Empty;
    public string QuietUninstallString { get; set; } = string.Empty;
    public string DisplayIcon { get; set; } = string.Empty;
    public string RegistryPath { get; set; } = string.Empty;
    public string Architecture { get; set; } = "neutral";
    public bool IsMachineScope { get; set; }
    public long? EstimatedSizeBytes { get; set; }
    public DateTimeOffset? InstallDate { get; set; }
    public string IconPath { get; set; } = string.Empty;

    // Latest update-check result. Persisted so the UI can show the previous result immediately.
    public UpdateState UpdateState { get; set; } = UpdateState.Unknown;
    public string LatestVersion { get; set; } = string.Empty;
    public string WingetId { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public InstallSourceKind SourceKind { get; set; } = InstallSourceKind.None;
    public string ReleaseNotesUrl { get; set; } = string.Empty;
    public UpdatePlan? UpdatePlan { get; set; }
    public string UpdateError { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasUpdate => UpdateState == UpdateState.Available;

    [JsonIgnore]
    public string Scope => IsMachineScope ? "machine" : "user";
}
