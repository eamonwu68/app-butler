using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace AppButler.Core.Utilities;

/// <summary>Natural, numeric-aware version comparison with SemVer prerelease support.</summary>
public static class VersionComparer
{
    private static readonly Regex NumericVersion = new(
        @"^(?<main>\d+(?:\.\d+)*)(?:-(?<pre>[0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Token = new(
        @"\d+|[A-Za-z]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsKnown(string? version) =>
        !string.IsNullOrWhiteSpace(version) && Regex.IsMatch(version, @"\d");

    public static bool SameVersion(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return string.IsNullOrWhiteSpace(left) && string.IsNullOrWhiteSpace(right);
        }

        return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase)
               || Compare(left, right) == 0;
    }

    /// <summary>Returns a positive value when left is newer, negative when right is newer.</summary>
    public static int Compare(string? left, string? right)
    {
        var a = Normalize(left);
        var b = Normalize(right);
        if (a == b)
        {
            return 0;
        }

        if (a.Length == 0 || b.Length == 0)
        {
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        if (TryParseNumeric(a, out var aParts, out var aPre) &&
            TryParseNumeric(b, out var bParts, out var bPre))
        {
            var max = Math.Max(aParts.Length, bParts.Length);
            for (var i = 0; i < max; i++)
            {
                var av = i < aParts.Length ? aParts[i] : BigInteger.Zero;
                var bv = i < bParts.Length ? bParts[i] : BigInteger.Zero;
                var cmp = av.CompareTo(bv);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            if (aPre is null && bPre is null)
            {
                return 0;
            }

            if (aPre is null)
            {
                return 1;
            }

            if (bPre is null)
            {
                return -1;
            }

            return ComparePrerelease(aPre, bPre);
        }

        return CompareNatural(a, b);
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var s = value.Trim().Normalize();
        s = Regex.Replace(s, @"^(?:version\s+|ver\s+|v(?=\d))", string.Empty, RegexOptions.IgnoreCase);
        s = s.TrimStart('<', '>', '=', '~', '^', ' ');
        s = s.Replace(',', '.');
        if (s.EndsWith(".0.0.0", StringComparison.Ordinal) && Regex.IsMatch(s, @"^\d+\.\d+\.\d+\.0$"))
        {
            // Keep the fourth segment: Windows file versions sometimes carry meaningful revisions.
        }

        return s.ToLowerInvariant();
    }

    private static bool TryParseNumeric(string value, out BigInteger[] parts, out string? prerelease)
    {
        var match = NumericVersion.Match(value);
        if (!match.Success)
        {
            parts = Array.Empty<BigInteger>();
            prerelease = null;
            return false;
        }

        parts = match.Groups["main"].Value
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => BigInteger.Parse(p, CultureInfo.InvariantCulture))
            .ToArray();
        prerelease = match.Groups["pre"].Success ? match.Groups["pre"].Value : null;
        return true;
    }

    private static int ComparePrerelease(string left, string right)
    {
        var a = left.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var b = right.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var max = Math.Max(a.Length, b.Length);
        for (var i = 0; i < max; i++)
        {
            if (i >= a.Length)
            {
                return -1;
            }

            if (i >= b.Length)
            {
                return 1;
            }

            var aIsNum = BigInteger.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var an);
            var bIsNum = BigInteger.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bn);
            int cmp;
            if (aIsNum && bIsNum)
            {
                cmp = an.CompareTo(bn);
            }
            else if (aIsNum)
            {
                cmp = -1;
            }
            else if (bIsNum)
            {
                cmp = 1;
            }
            else
            {
                cmp = string.Compare(a[i], b[i], StringComparison.OrdinalIgnoreCase);
            }

            if (cmp != 0)
            {
                return cmp;
            }
        }

        return 0;
    }

    private static int CompareNatural(string left, string right)
    {
        var a = Token.Matches(left).Select(m => m.Value).ToArray();
        var b = Token.Matches(right).Select(m => m.Value).ToArray();
        var max = Math.Max(a.Length, b.Length);
        for (var i = 0; i < max; i++)
        {
            if (i >= a.Length)
            {
                return -1;
            }

            if (i >= b.Length)
            {
                return 1;
            }

            var aIsNum = BigInteger.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var an);
            var bIsNum = BigInteger.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var bn);
            int cmp;
            if (aIsNum && bIsNum)
            {
                cmp = an.CompareTo(bn);
            }
            else if (aIsNum != bIsNum)
            {
                cmp = aIsNum ? 1 : -1;
            }
            else
            {
                cmp = string.Compare(a[i], b[i], StringComparison.OrdinalIgnoreCase);
            }

            if (cmp != 0)
            {
                return cmp;
            }
        }

        return 0;
    }
}
