using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace AppButler.Core.Utilities;

/// <summary>
/// How far the installed version trails the latest version. Updates are prioritised by the most
/// significant version segment that differs (major, then minor, patch, build).
/// </summary>
public readonly record struct VersionGap(bool IsKnown, long Major, long Minor, long Patch, long Build)
{
    private static readonly Regex NumericOnly = new(
        @"^(?<main>\d+(?:\.\d+)*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static VersionGap None => new(false, 0, 0, 0, 0);

    public static VersionGap Compute(string? installedVersion, string? latestVersion)
    {
        var installed = Normalize(installedVersion);
        var latest = Normalize(latestVersion);
        if (installed.Length == 0 || latest.Length == 0)
        {
            return None;
        }

        var matchA = NumericOnly.Match(installed);
        var matchB = NumericOnly.Match(latest);
        if (!matchA.Success || !matchB.Success)
        {
            return None;
        }

        var a = ParseParts(matchA.Groups["main"].Value);
        var b = ParseParts(matchB.Groups["main"].Value);
        long Diff(int index)
        {
            var oldValue = index < a.Length ? a[index] : 0;
            var newValue = index < b.Length ? b[index] : 0;
            return Math.Max(0, newValue - oldValue);
        }

        return new VersionGap(true, Diff(0), Diff(1), Diff(2), Diff(3));
    }

    /// <summary>Returns negative when left should sort before right (left has the larger version gap).</summary>
    public static int ComparePriorityDescending(VersionGap left, VersionGap right)
    {
        var cmp = right.IsKnown.CompareTo(left.IsKnown);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = right.Major.CompareTo(left.Major);
        if (cmp != 0) return cmp;
        cmp = right.Minor.CompareTo(left.Minor);
        if (cmp != 0) return cmp;
        cmp = right.Patch.CompareTo(left.Patch);
        if (cmp != 0) return cmp;
        return right.Build.CompareTo(left.Build);
    }

    public string BadgeText
    {
        get
        {
            if (!IsKnown)
            {
                return "版本差距未知";
            }

            if (Major > 0) return $"跨 {Major} 个主版本";
            if (Minor > 0) return $"领先 {Minor} 个次版本";
            if (Patch > 0) return $"领先 {Patch} 个修订版本";
            if (Build > 0) return $"领先 {Build} 个构建版本";
            return "版本更新";
        }
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = value.Trim();
        text = Regex.Replace(text, @"^(?:version\s+|ver\s+|v(?=\d))", string.Empty, RegexOptions.IgnoreCase);
        text = text.TrimStart('<', '>', '=', '~', '^', ' ').Replace(',', '.');
        return text.ToLowerInvariant();
    }

    private static long[] ParseParts(string main)
    {
        return main.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(part =>
            {
                var number = BigInteger.Parse(part, CultureInfo.InvariantCulture);
                return number > long.MaxValue ? long.MaxValue : (long)number;
            })
            .ToArray();
    }
}
