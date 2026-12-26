namespace AppButler.Core.Utilities;

public static class AppIdentity
{
    /// <summary>
    /// Stable per-application preference key that survives patch updates and registry InstallSource changes:
    /// normalized display name plus publisher. Version numbers and architecture markers are ignored.
    /// </summary>
    public static string ExclusionKey(InstalledAppLike app) =>
        TextNormalizer.CompactName(app.Name) + "|" + TextNormalizer.Compact(app.Publisher);
}

/// <summary>Minimal shape used by preference keys; InstalledApp satisfies it.</summary>
public interface InstalledAppLike
{
    string Name { get; }
    string Publisher { get; }
}
