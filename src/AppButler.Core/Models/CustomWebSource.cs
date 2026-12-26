namespace AppButler.Core.Models;

/// <summary>A user-bound official page that AppButler re-checks for version and download information.</summary>
public sealed class CustomWebSource
{
    public string AppId { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public string PageUrl { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    /// <summary>msi, wix, inno, nullsoft, burn or auto.</summary>
    public string InstallerType { get; set; } = "auto";
    public double Confidence { get; set; }
    public string ExtractMethod { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset LastCheckedAt { get; set; }
    public string LastError { get; set; } = string.Empty;
}

/// <summary>Structured result returned by the rule-based and/or AI-assisted web page sniffer.</summary>
public sealed class WebProbeResult
{
    public string LatestVersion { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string InstallerType { get; set; } = "auto";
    public double Confidence { get; set; }
    public string ExtractMethod { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
}
