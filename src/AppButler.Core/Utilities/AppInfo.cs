using System.Reflection;

namespace AppButler.Core.Utilities;

public static class AppInfo
{
    public static string Version { get; } = ReadVersion();
    public static string UserAgent => $"AppButler/{Version} (Windows desktop app manager)";

    private static string ReadVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            return info.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}
