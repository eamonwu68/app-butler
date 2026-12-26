namespace AppButler.Core.Utilities;

public sealed class AppPaths
{
    public const string DataDirEnvironmentVariable = "APPBUTLER_DATA_DIR";

    public AppPaths(string dataDir)
    {
        DataDir = Path.GetFullPath(dataDir);
    }

    public string DataDir { get; }
    public string SettingsFile => Path.Combine(DataDir, "settings.json");
    public string StateFile => Path.Combine(DataDir, "state.json");
    public string HistoryFile => Path.Combine(DataDir, "history.json");
    public string CustomSourcesFile => Path.Combine(DataDir, "custom-sources.json");
    public string IconsDir => Path.Combine(DataDir, "icons");
    public string DownloadsDir => Path.Combine(DataDir, "downloads");
    public string JobsDir => Path.Combine(DataDir, "jobs");
    public string LogsDir => Path.Combine(DataDir, "logs");

    public static AppPaths CreateDefault()
    {
        var custom = Environment.GetEnvironmentVariable(DataDirEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return new AppPaths(custom);
        }

        return new AppPaths(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AppButler"));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(IconsDir);
        Directory.CreateDirectory(DownloadsDir);
        Directory.CreateDirectory(JobsDir);
        Directory.CreateDirectory(LogsDir);
    }
}
