namespace AppButler.Core.Models;

public sealed class AppSettings
{
    public bool AutoCheckOnLaunch { get; set; } = true;
    /// <summary>Background check interval in hours. 0 means manual checks only.</summary>
    public int CheckIntervalHours { get; set; } = 6;
    public bool MinimizeToTray { get; set; }
    public bool StartWithWindows { get; set; }
    /// <summary>Maximum number of updates downloaded/installed in parallel. Allowed range: 2–10.</summary>
    public int MaxParallelUpdates { get; set; } = 5;
    /// <summary>Stable keys of applications whose updates the user chose to ignore.</summary>
    public List<string> ExcludedApps { get; set; } = new();

    // User-supplied DeepSeek-compatible API configuration. The key is stored DPAPI-protected.
    public bool WebSniffAiEnabled { get; set; }
    public string DeepSeekApiBaseUrl { get; set; } = "https://api.deepseek.com";
    public string DeepSeekModel { get; set; } = "deepseek-chat";
    public string DeepSeekApiKeyProtected { get; set; } = string.Empty;

    public AppSettings Copy() => new()
    {
        AutoCheckOnLaunch = AutoCheckOnLaunch,
        CheckIntervalHours = CheckIntervalHours,
        MinimizeToTray = MinimizeToTray,
        StartWithWindows = StartWithWindows,
        MaxParallelUpdates = MaxParallelUpdates,
        ExcludedApps = new List<string>(ExcludedApps),
        WebSniffAiEnabled = WebSniffAiEnabled,
        DeepSeekApiBaseUrl = DeepSeekApiBaseUrl,
        DeepSeekModel = DeepSeekModel,
        DeepSeekApiKeyProtected = DeepSeekApiKeyProtected,
    };
}

public sealed class PersistedState
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset? LastCheckTime { get; set; }
    public List<InstalledApp> Apps { get; set; } = new();
}
