using System.Text;

namespace AppButler.Core.Services;

/// <summary>Infers silent-install parameters for a downloaded installer when a web source did not specify them.</summary>
public static class InstallerTypeDetector
{
    public static string ResolveType(string filePath, string? hint = null)
    {
        var normalizedHint = (hint ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedHint is "msi" or "wix")
        {
            return filePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? "msi" : normalizedHint;
        }

        if (normalizedHint is "inno" or "nullsoft" or "burn")
        {
            return normalizedHint;
        }

        if (filePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            return "msi";
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            var sample = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 4_000_000));
            if (sample.Contains("Inno Setup", StringComparison.OrdinalIgnoreCase) ||
                sample.Contains("InnoSetup", StringComparison.OrdinalIgnoreCase))
            {
                return "inno";
            }

            if (sample.Contains("Nullsoft.NSIS", StringComparison.OrdinalIgnoreCase) ||
                sample.Contains("Nullsoft Install System", StringComparison.OrdinalIgnoreCase))
            {
                return "nullsoft";
            }

            if (sample.Contains("WixBundle", StringComparison.OrdinalIgnoreCase) ||
                sample.Contains("Burn engine", StringComparison.OrdinalIgnoreCase))
            {
                return "burn";
            }
        }
        catch (IOException)
        {
            // The caller reports an actionable failure if the type cannot be inferred.
        }

        return "unknown";
    }

    public static bool TryBuildSilentArguments(string installerType, out bool usesMsiExec, out string arguments)
    {
        var (ok, msi, args) = WingetPlanBuilder.BuildArguments(installerType, new WingetSwitchSet());
        usesMsiExec = msi;
        arguments = args;
        return ok;
    }
}
