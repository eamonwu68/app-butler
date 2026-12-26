using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class SettingsStore
{
    private readonly string _path;

    public SettingsStore(string path)
    {
        _path = path;
    }

    public AppSettings Load()
    {
        var settings = JsonFile.Read<AppSettings>(_path) ?? new AppSettings();
        if (settings.CheckIntervalHours is not (0 or 1 or 6 or 12 or 24))
        {
            settings.CheckIntervalHours = 6;
        }

        if (settings.MaxParallelUpdates is < 2 or > 10)
        {
            settings.MaxParallelUpdates = 5;
        }

        return settings;
    }

    public void Save(AppSettings settings) => JsonFile.Write(_path, settings);
}
