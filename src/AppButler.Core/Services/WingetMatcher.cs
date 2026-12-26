using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>Matches registry applications to Winget catalog rows using names, package IDs, versions and publishers.</summary>
public static class WingetMatcher
{
    public static Dictionary<string, WingetRow> Match(IReadOnlyList<InstalledApp> apps, IReadOnlyList<WingetRow> rows)
    {
        var pairs = new List<(InstalledApp App, WingetRow Row, int Score, bool VersionMatch)>();
        foreach (var app in apps)
        {
            foreach (var row in rows)
            {
                var score = Score(app, row, out var versionMatch);
                if (score >= 82)
                {
                    pairs.Add((app, row, score, versionMatch));
                }
            }
        }

        pairs.Sort((a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = b.VersionMatch.CompareTo(a.VersionMatch);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = string.Compare(a.Row.Id, b.Row.Id, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.App.Id, b.App.Id, StringComparison.Ordinal);
        });

        var result = new Dictionary<string, WingetRow>(StringComparer.Ordinal);
        var usedRows = new HashSet<WingetRow>();
        foreach (var pair in pairs)
        {
            if (result.ContainsKey(pair.App.Id) || usedRows.Contains(pair.Row))
            {
                continue;
            }

            result[pair.App.Id] = pair.Row;
            usedRows.Add(pair.Row);
        }

        return result;
    }

    public static int Score(InstalledApp app, WingetRow row) => Score(app, row, out _);

    private static int Score(InstalledApp app, WingetRow row, out bool versionMatch)
    {
        versionMatch = VersionComparer.IsKnown(app.InstalledVersion) &&
                       VersionComparer.IsKnown(row.Version) &&
                       VersionComparer.Compare(app.InstalledVersion, row.Version) == 0;

        var appName = TextNormalizer.NormalizeName(app.Name);
        var rowName = TextNormalizer.NormalizeName(row.Name);
        var appCompact = TextNormalizer.Compact(appName);
        var rowCompact = TextNormalizer.Compact(rowName);
        var rowRawCompact = TextNormalizer.Compact(row.Name);
        if (appCompact.Length < 2)
        {
            return 0;
        }

        var score = 0;
        if (appCompact == rowRawCompact || appCompact == rowCompact)
        {
            score = 110;
        }
        else if (appName == rowName)
        {
            score = 108;
        }
        else
        {
            var candidates = TextNormalizer.PackageNameCandidates(row.Id);
            if (candidates.Contains(appCompact, StringComparer.Ordinal))
            {
                score = 102;
            }
            else if (versionMatch || !VersionComparer.IsKnown(row.Version))
            {
                // Prefix and token-similarity fallbacks are only trusted when the versions corroborate the match.
                if (appCompact.Length >= 5 && rowCompact.Length >= 5 &&
                    (appCompact.StartsWith(rowCompact, StringComparison.Ordinal) ||
                     rowCompact.StartsWith(appCompact, StringComparison.Ordinal)) &&
                    Math.Abs(appCompact.Length - rowCompact.Length) <= 8)
                {
                    score = 86;
                }
                else if (versionMatch)
                {
                    var aTokens = TextNormalizer.WordTokens(app.Name).ToHashSet(StringComparer.Ordinal);
                    var bTokens = TextNormalizer.WordTokens(row.Name).ToHashSet(StringComparer.Ordinal);
                    if (aTokens.Count >= 2 && bTokens.Count >= 2)
                    {
                        var intersection = aTokens.Count(bTokens.Contains);
                        var union = aTokens.Count + bTokens.Count - intersection;
                        var similarity = union == 0 ? 0 : (double)intersection / union;
                        if (similarity >= 0.8)
                        {
                            score = 84;
                        }
                    }
                }
            }
        }

        if (score == 0)
        {
            return 0;
        }

        if (versionMatch)
        {
            score += 8;
        }

        var packagePublisher = TextNormalizer.Compact(TextNormalizer.PackagePublisher(row.Id));
        var appPublisher = TextNormalizer.Compact(app.Publisher);
        if (packagePublisher.Length >= 3 && appPublisher.Length >= 3)
        {
            if (appPublisher.Contains(packagePublisher, StringComparison.Ordinal))
            {
                score += 4;
            }
            else if (!appCompact.Contains(packagePublisher, StringComparison.Ordinal))
            {
                score -= 6;
            }
        }

        return score;
    }
}
