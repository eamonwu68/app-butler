using System.Runtime.InteropServices;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class WingetSwitchSet
{
    public string Silent { get; set; } = string.Empty;
    public string SilentWithProgress { get; set; } = string.Empty;
    public string Custom { get; set; } = string.Empty;
}

public sealed class WingetInstaller
{
    public string Architecture { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string InstallerType { get; set; } = string.Empty;
    public string InstallerUrl { get; set; } = string.Empty;
    public string InstallerSha256 { get; set; } = string.Empty;
    public string InstallerLocale { get; set; } = string.Empty;
    public WingetSwitchSet Switches { get; } = new();
}

public sealed class WingetManifest
{
    public string PackageIdentifier { get; set; } = string.Empty;
    public string PackageVersion { get; set; } = string.Empty;
    public string InstallerType { get; set; } = string.Empty;
    public WingetSwitchSet GlobalSwitches { get; } = new();
    public List<WingetInstaller> Installers { get; } = new();
}

/// <summary>
/// A deliberately small, dependency-free parser for the fields AppButler needs from
/// Winget's *.installer.yaml manifests. Unknown fields are ignored.
/// </summary>
public static class WingetManifestParser
{
    public static WingetManifest Parse(string yaml)
    {
        var manifest = new WingetManifest();
        if (string.IsNullOrWhiteSpace(yaml))
        {
            return manifest;
        }

        var inInstallers = false;
        var installerListIndent = -1;
        WingetInstaller? current = null;
        WingetSwitchSet? switchBlock = null;

        foreach (var rawLine in yaml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var trimmedStart = rawLine.TrimStart(' ');
            if (trimmedStart.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var indent = rawLine.Length - trimmedStart.Length;
            var trimmed = trimmedStart.TrimEnd();

            if (!inInstallers)
            {
                if (indent == 0 && trimmed.Equals("Installers:", StringComparison.Ordinal))
                {
                    inInstallers = true;
                    installerListIndent = -1;
                    current = null;
                    switchBlock = null;
                    continue;
                }

                if (indent == 0)
                {
                    ParseKeyValue(trimmed, out var key, out var value);
                    switchBlock = null;
                    switch (key)
                    {
                        case "PackageIdentifier":
                            manifest.PackageIdentifier = Unquote(value);
                            break;
                        case "PackageVersion":
                            manifest.PackageVersion = Unquote(value);
                            break;
                        case "InstallerType":
                            manifest.InstallerType = Unquote(value);
                            break;
                        case "InstallerSwitches":
                            if (value.Length == 0)
                            {
                                switchBlock = manifest.GlobalSwitches;
                            }
                            break;
                    }
                }
                else if (switchBlock is not null)
                {
                    ParseKeyValue(trimmed, out var key, out var value);
                    AssignSwitch(switchBlock, key, Unquote(value));
                }

                continue;
            }

            if (trimmedStart.StartsWith("- ", StringComparison.Ordinal))
            {
                if (installerListIndent < 0)
                {
                    installerListIndent = indent;
                }

                if (indent == installerListIndent)
                {
                    current = new WingetInstaller();
                    manifest.Installers.Add(current);
                    switchBlock = null;
                    ParseKeyValue(trimmedStart[2..], out var key, out var value);
                    AssignInstaller(current, key, Unquote(value));
                }

                continue;
            }

            if (indent <= installerListIndent)
            {
                // A new top-level section ends the installer list.
                inInstallers = false;
                current = null;
                switchBlock = null;
                if (indent == 0 && trimmed.Equals("Installers:", StringComparison.Ordinal))
                {
                    inInstallers = true;
                }
                else if (indent == 0)
                {
                    ParseKeyValue(trimmed, out var key, out var value);
                    if (key == "InstallerType")
                    {
                        manifest.InstallerType = Unquote(value);
                    }
                    else if (key == "InstallerSwitches" && value.Length == 0)
                    {
                        switchBlock = manifest.GlobalSwitches;
                    }
                }

                continue;
            }

            if (current is null)
            {
                continue;
            }

            ParseKeyValue(trimmed, out var nestedKey, out var nestedValue);
            if (nestedValue.Length == 0 && nestedKey == "InstallerSwitches")
            {
                switchBlock = current.Switches;
                continue;
            }

            if (switchBlock is not null && indent >= installerListIndent + 4 && IsSwitchKey(nestedKey))
            {
                AssignSwitch(switchBlock, nestedKey, Unquote(nestedValue));
                continue;
            }

            if (indent == installerListIndent + 2)
            {
                switchBlock = null;
                AssignInstaller(current, nestedKey, Unquote(nestedValue));
            }
        }

        return manifest;
    }

    private static bool IsSwitchKey(string key) =>
        key is "Silent" or "SilentWithProgress" or "Custom";

    private static void AssignSwitch(WingetSwitchSet switches, string key, string value)
    {
        switch (key)
        {
            case "Silent":
                switches.Silent = value;
                break;
            case "SilentWithProgress":
                switches.SilentWithProgress = value;
                break;
            case "Custom":
                switches.Custom = value;
                break;
        }
    }

    private static void AssignInstaller(WingetInstaller installer, string key, string value)
    {
        switch (key)
        {
            case "Architecture":
                installer.Architecture = value;
                break;
            case "Scope":
                installer.Scope = value;
                break;
            case "InstallerType":
                installer.InstallerType = value;
                break;
            case "InstallerUrl":
                installer.InstallerUrl = value;
                break;
            case "InstallerSha256":
                installer.InstallerSha256 = value;
                break;
            case "InstallerLocale":
                installer.InstallerLocale = value;
                break;
        }
    }

    private static void ParseKeyValue(string text, out string key, out string value)
    {
        var colon = text.IndexOf(':');
        if (colon < 0)
        {
            key = string.Empty;
            value = string.Empty;
            return;
        }

        key = text[..colon].Trim();
        value = text[(colon + 1)..].Trim();
    }

    private static string Unquote(string value)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value[0] == '\'')
        {
            var end = value.LastIndexOf('\'');
            if (end > 0)
            {
                return value[1..end].Replace("''", "'");
            }
        }
        else if (value[0] == '"')
        {
            var end = value.LastIndexOf('"');
            if (end > 0)
            {
                return value[1..end].Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
        }
        else
        {
            var comment = value.IndexOf(" #", StringComparison.Ordinal);
            if (comment >= 0)
            {
                value = value[..comment];
            }
        }

        return value.Trim();
    }
}

public static class WingetPlanBuilder
{
    public static UpdatePlan? BuildPlan(WingetManifest manifest, InstalledApp app, string targetVersion)
    {
        var installers = manifest.Installers
            .Where(i => IsHttpUrl(i.InstallerUrl))
            .ToList();
        if (installers.Count == 0)
        {
            return null;
        }

        var osArch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var appScope = app.Scope;
        WingetInstaller? chosen = null;
        var bestRank = int.MaxValue;
        foreach (var installer in installers)
        {
            var archRank = ArchitectureRank(installer.Architecture, osArch);
            if (archRank >= 9)
            {
                continue;
            }

            var scopeRank = string.IsNullOrWhiteSpace(installer.Scope)
                ? 1
                : installer.Scope.Equals(appScope, StringComparison.OrdinalIgnoreCase) ? 0 : 9;
            if (scopeRank >= 9)
            {
                continue;
            }

            var rank = archRank * 10 + scopeRank;
            if (rank < bestRank)
            {
                bestRank = rank;
                chosen = installer;
            }
        }

        if (chosen is null)
        {
            return null;
        }

        var type = (string.IsNullOrWhiteSpace(chosen.InstallerType) ? manifest.InstallerType : chosen.InstallerType)
            .Trim().ToLowerInvariant();
        var switches = new WingetSwitchSet
        {
            Silent = FirstNonEmpty(chosen.Switches.Silent, manifest.GlobalSwitches.Silent),
            SilentWithProgress = FirstNonEmpty(chosen.Switches.SilentWithProgress, manifest.GlobalSwitches.SilentWithProgress),
            Custom = FirstNonEmpty(chosen.Switches.Custom, manifest.GlobalSwitches.Custom),
        };
        var (ok, usesMsiExec, arguments) = BuildArguments(type, switches);
        if (!ok)
        {
            return null;
        }

        return new UpdatePlan
        {
            Mode = InstallMode.DirectDownload,
            SourceKind = InstallSourceKind.WingetManifest,
            SourceName = "winget 官方清单",
            TargetVersion = targetVersion,
            InstallerUrl = chosen.InstallerUrl,
            Sha256 = chosen.InstallerSha256.Trim().ToLowerInvariant(),
            InstallerType = type,
            Arguments = arguments,
            UsesMsiExec = usesMsiExec,
            Architecture = chosen.Architecture,
            Scope = chosen.Scope,
            WingetId = manifest.PackageIdentifier,
            ProviderDetail = "安装包来自软件官方下载地址，由应用管家直接下载、校验并静默安装。",
        };
    }

    public static (bool Ok, bool UsesMsiExec, string Arguments) BuildArguments(string type, WingetSwitchSet switches)
    {
        var custom = switches.Custom.Trim();
        switch (type)
        {
            case "inno":
                return (true, false, Combine(FirstNonEmpty(switches.Silent, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-"), custom));
            case "nullsoft":
                return (true, false, Combine(FirstNonEmpty(switches.Silent, "/S"), custom));
            case "burn":
                return (true, false, Combine(FirstNonEmpty(switches.Silent, "/quiet /norestart"), custom));
            case "wix":
            case "msi":
            {
                var extra = Combine(custom, switches.Silent.Contains("/q", StringComparison.OrdinalIgnoreCase) ? string.Empty : switches.Silent);
                return (true, true, Combine("/i \"{file}\" /qn /norestart", extra));
            }
            case "exe":
            {
                if (string.IsNullOrWhiteSpace(switches.Silent))
                {
                    return (false, false, string.Empty);
                }

                return (true, false, Combine(switches.Silent, custom));
            }
            default:
                // MSIX, zip/portable packages and unknown installer types are delegated to Winget.
                return (false, false, string.Empty);
        }
    }

    private static int ArchitectureRank(string installerArch, string osArch)
    {
        var arch = installerArch.Trim().ToLowerInvariant();
        if (arch.Length == 0 || arch == "neutral")
        {
            return 1;
        }

        if (arch == osArch)
        {
            return 0;
        }

        if (osArch == "x64" && arch == "x86")
        {
            return 2;
        }

        if (osArch == "arm64" && arch == "x64")
        {
            return 3;
        }

        return 9;
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string FirstNonEmpty(string first, string second) =>
        string.IsNullOrWhiteSpace(first) ? second : first;

    private static string Combine(params string[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
}
