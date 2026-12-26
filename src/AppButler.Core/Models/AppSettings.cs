namespace AppButler.Core.Models;

public sealed class AppSettings
{
    public bool AutoCheckOnLaunch { get; set; } = true;
    /// <summary>Background check interval in hours. 0 means manual checks only.</summary>
    public int CheckIntervalHours { get; set; } = 6;
    public bool MinimizeToTray { get; set; }
    public bool StartWithWindows { get; set; }

    public AppSettings Copy() => new()
    {
        AutoCheckOnLaunch = AutoCheckOnLaunch,
        CheckIntervalHours = CheckIntervalHours,
        MinimizeToTray = MinimizeToTray,
        StartWithWindows = StartWithWindows,
    };
}

public sealed class PersistedState
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset? LastCheckTime { get; set; }
    public List<InstalledApp> Apps { get; set; } = new();
}
