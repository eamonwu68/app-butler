using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AppButler.Core.Models;
using AppButler.Core.Utilities;
using Microsoft.Win32;

namespace AppButler.Core.Services;

/// <summary>Discovers installed Win32 applications from the registry keys used by "Apps &amp; features".</summary>
public sealed class RegistryAppScanner : IAppScanner
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string WowUninstallPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly Regex UpdateName = new(
        @"^(?:security\s+update|update\s+for|hotfix\s+for|definition\s+update|kb\d{6,})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly IconService _icons;

    public RegistryAppScanner(IconService icons)
    {
        _icons = icons;
    }

    public Task<List<InstalledApp>> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(cancellationToken), cancellationToken);

    public List<InstalledApp> Scan(CancellationToken cancellationToken = default)
    {
        var raw = new List<InstalledApp>();

        ReadHive(RegistryHive.LocalMachine, RegistryView.Registry64, UninstallPath, true, "x64", raw, cancellationToken);
        ReadHive(RegistryHive.LocalMachine, RegistryView.Registry64, WowUninstallPath, true, "x86", raw, cancellationToken);
        ReadHive(RegistryHive.CurrentUser, RegistryView.Registry64, UninstallPath, false, "neutral", raw, cancellationToken);
        ReadHive(RegistryHive.CurrentUser, RegistryView.Registry64, WowUninstallPath, false, "x86", raw, cancellationToken);

        // Registry order is deliberate: 64-bit machine entries win over duplicate per-user or 32-bit entries.
        var unique = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in raw)
        {
            var key = string.Join('|',
                TextNormalizer.CompactName(app.Name),
                VersionComparer.IsKnown(app.InstalledVersion) ? app.InstalledVersion.Trim().ToLowerInvariant() : string.Empty,
                app.Architecture,
                TextNormalizer.Compact(app.Publisher));
            if (seen.Add(key))
            {
                unique.Add(app);
            }
        }

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8),
            CancellationToken = cancellationToken,
        };
        Parallel.ForEach(unique, options, app =>
        {
            app.IconPath = _icons.GetOrCreateIcon(app);
        });

        return unique
            .OrderBy(a => a.Name, StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), ignoreCase: true))
            .ThenBy(a => a.InstalledVersion, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ReadHive(
        RegistryHive hive,
        RegistryView view,
        string subPath,
        bool machineScope,
        string architecture,
        List<InstalledApp> output,
        CancellationToken cancellationToken)
    {
        var hiveLabel = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(subPath, writable: false);
            if (root is null)
            {
                return;
            }

            foreach (var keyName in root.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var key = root.OpenSubKey(keyName, writable: false);
                    if (key is null)
                    {
                        continue;
                    }

                    var app = ReadEntry(key, $@"{hiveLabel}\{subPath}\{keyName}", machineScope, architecture);
                    if (app is not null)
                    {
                        output.Add(app);
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    Log.Warn($"跳过无法读取的卸载项：{hiveLabel}\\{subPath}\\{keyName}");
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Warn($"读取注册表卸载位置失败：{hiveLabel}\\{subPath}：{ex.Message}");
        }
    }

    internal static InstalledApp? ReadEntry(RegistryKey key, string registryPath, bool machineScope, string architecture)
    {
        var name = CleanString(key.GetValue("DisplayName"));
        if (string.IsNullOrWhiteSpace(name) || UpdateName.IsMatch(name))
        {
            return null;
        }

        if (ReadInt(key.GetValue("SystemComponent")) == 1)
        {
            return null;
        }

        var releaseType = CleanString(key.GetValue("ReleaseType"));
        if (ContainsAny(releaseType, "update", "hotfix", "security") ||
            !string.IsNullOrWhiteSpace(CleanString(key.GetValue("ParentKeyName"))) ||
            !string.IsNullOrWhiteSpace(CleanString(key.GetValue("ParentDisplayName"))))
        {
            return null;
        }

        var uninstall = CleanString(key.GetValue("UninstallString"));
        var quietUninstall = CleanString(key.GetValue("QuietUninstallString"));
        if (string.IsNullOrWhiteSpace(uninstall) && string.IsNullOrWhiteSpace(quietUninstall))
        {
            return null;
        }

        var version = CleanString(key.GetValue("DisplayVersion"));
        var publisher = CleanString(key.GetValue("Publisher"));
        var location = CleanString(key.GetValue("InstallLocation"));
        var estimatedKb = ReadLong(key.GetValue("EstimatedSize"));
        DateTimeOffset? installDate = null;
        var rawDate = CleanString(key.GetValue("InstallDate"));
        if (DateTime.TryParseExact(rawDate, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            installDate = new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Local));
        }

        return new InstalledApp
        {
            Id = "app_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(registryPath.ToLowerInvariant()))).ToLowerInvariant()[..16],
            Name = name,
            Publisher = publisher,
            InstalledVersion = version,
            InstallLocation = location,
            UninstallString = uninstall,
            QuietUninstallString = quietUninstall,
            DisplayIcon = CleanString(key.GetValue("DisplayIcon")),
            RegistryPath = registryPath,
            Architecture = architecture,
            IsMachineScope = machineScope,
            EstimatedSizeBytes = estimatedKb is > 0 ? estimatedKb * 1024 : null,
            InstallDate = installDate,
        };
    }

    private static string CleanString(object? value)
    {
        var text = value?.ToString();
        return string.IsNullOrWhiteSpace(text) ? string.Empty : text.Replace("\0", string.Empty).Trim();
    }

    private static int ReadInt(object? value)
    {
        try
        {
            return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    private static long ReadLong(object? value)
    {
        try
        {
            if (value is null)
            {
                return 0;
            }

            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    private static bool ContainsAny(string value, params string[] needles) =>
        needles.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase));
}
