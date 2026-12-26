using System.Text;
using System.Text.RegularExpressions;

namespace AppButler.Core.Utilities;

/// <summary>Normalizes display names so registry entries can be matched with package-catalog rows.</summary>
public static class TextNormalizer
{
    private static readonly Regex BracketedNoise = new(
        @"[\(\（\[【]\s*(?:x64|x86|amd64|arm64|64[\s-]?bit|32[\s-]?bit|user|machine|version\s*v?[\d.]+|v?\d+(?:\.\d+)+(?:\s*x(?:64|86))?)\s*[\)\）\]】]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex VersionNoise = new(
        @"\b(?:version\s+v?[\d][\w.\-]*|v\d+(?:\.\d+)*|\d+(?:\.\d+)+(?:[-+][0-9a-z.]+)?)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ArchNoise = new(
        @"\b(?:x64|x86|amd64|arm64|64[\s-]?bit|32[\s-]?bit|win64|win32)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NonNameChars = new(
        @"[^\p{L}\p{N}+#]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NonAlphanumeric = new(
        @"[^\p{L}\p{N}]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var s = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        s = s.Replace("™", " ").Replace("®", " ").Replace("©", " ");
        s = BracketedNoise.Replace(s, " ");
        s = VersionNoise.Replace(s, " ");
        s = ArchNoise.Replace(s, " ");
        s = NonNameChars.Replace(s, " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public static string Compact(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return NonAlphanumeric.Replace(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), string.Empty);
    }

    public static string CompactName(string? name) => Compact(NormalizeName(name));

    /// <summary>Publisher part of a Winget package identifier (the text before the first dot).</summary>
    public static string PackagePublisher(string packageId)
    {
        var index = packageId.IndexOf('.');
        return index > 0 ? packageId[..index] : string.Empty;
    }

    /// <summary>All plausible package-name forms that a registry display name may match.</summary>
    public static IReadOnlyList<string> PackageNameCandidates(string packageId)
    {
        var firstDot = packageId.IndexOf('.');
        if (firstDot < 0 || firstDot == packageId.Length - 1)
        {
            return Array.Empty<string>();
        }

        var rest = packageId[(firstDot + 1)..];
        var parts = rest.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var last = parts.Length > 0 ? parts[^1] : rest;
        var candidates = new HashSet<string>(StringComparer.Ordinal)
        {
            Compact(rest),
            Regex.Replace(Compact(rest), @"\d+$", string.Empty),
            Compact(last),
            Regex.Replace(Compact(last), @"\d+$", string.Empty),
        };
        candidates.RemoveWhere(c => c.Length < 3);
        candidates.Remove("app");
        return candidates.ToList();
    }

    public static IReadOnlyList<string> WordTokens(string? value)
    {
        var normalized = NormalizeName(value);
        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }
}
