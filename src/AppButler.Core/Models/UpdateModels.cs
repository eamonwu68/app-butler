namespace AppButler.Core.Models;

/// <summary>How a concrete update is downloaded and installed.</summary>
public sealed class UpdatePlan
{
    public InstallMode Mode { get; set; }
    public InstallSourceKind SourceKind { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public string TargetVersion { get; set; } = string.Empty;

    // Direct-download details (Mode == DirectDownload).
    public string InstallerUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long? SizeBytes { get; set; }
    public string InstallerType { get; set; } = string.Empty;
    /// <summary>Arguments passed to the installer. "{file}" is replaced with the downloaded file path.</summary>
    public string Arguments { get; set; } = string.Empty;
    public bool UsesMsiExec { get; set; }
    public string Architecture { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    /// <summary>When true, an installer without an official checksum may proceed only if its Authenticode signature is trusted.</summary>
    public bool AllowSignatureFallback { get; set; }
    /// <summary>When true, the installer type is inferred from the downloaded file (used by web-sniffed sources).</summary>
    public bool InferInstallerType { get; set; }

    // Winget fallback details (Mode == WingetFallback).
    public string WingetId { get; set; } = string.Empty;

    public string ProviderDetail { get; set; } = string.Empty;
}

/// <summary>A version observation returned by an update source for one installed application.</summary>
public sealed class UpdateCandidate
{
    public string AppId { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public bool DetectedNewer { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public InstallSourceKind SourceKind { get; set; }
    public string ReleaseNotesUrl { get; set; } = string.Empty;
    public UpdatePlan? Plan { get; set; }
    public string WingetId { get; set; } = string.Empty;
}

public sealed class CheckReport
{
    public DateTimeOffset CheckedAt { get; set; }
    public bool WingetAvailable { get; set; }
    public string WingetStatus { get; set; } = string.Empty;
    public int OfficialSourceErrors { get; set; }
    public List<string> Notices { get; set; } = new();
    public int AvailableCount { get; set; }
    public int UpToDateCount { get; set; }
    public int UnknownCount { get; set; }
}

public sealed class UpdateProgress
{
    public int Index { get; set; }
    public string Stage { get; set; } = string.Empty;
    public double? Percent { get; set; }
    public string Message { get; set; } = string.Empty;
    public long BytesReceived { get; set; }
    public long? TotalBytes { get; set; }
}

public sealed class UpdateItemResult
{
    public int Index { get; set; }
    public UpdateOutcome Outcome { get; set; }
    public string Error { get; set; } = string.Empty;
    public string Log { get; set; } = string.Empty;
    public int? ExitCode { get; set; }
    public bool RebootRequired { get; set; }
    public string Note { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public InstallSourceKind SourceKind { get; set; }
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long DownloadedBytes { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
}
