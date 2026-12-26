using System.Text.RegularExpressions;

namespace AppButler.Core.Services;

public sealed record WingetRow(string Name, string Id, string Version, string Available);

public sealed class WingetListResult
{
    public bool Success { get; init; }
    public string Error { get; init; } = string.Empty;
    public List<WingetRow> Rows { get; init; } = new();
}

/// <summary>Parses the fixed-column table printed by "winget list --source winget".</summary>
public static class WingetTableParser
{
    private static readonly Regex Separator = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly Regex PackageId = new(
        @"^(?=[A-Za-z0-9_.+\-]*[A-Za-z])[A-Za-z0-9][A-Za-z0-9_.+\-]*\.[A-Za-z0-9_.+\-]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static List<WingetRow> ParseList(string output)
    {
        var rows = new List<WingetRow>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return rows;
        }

        var lines = output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var headerIndex = -1;
        var hasSourceColumn = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var probe = Separator.Replace(lines[i].Trim(), " ");
            if (probe.StartsWith("Name Id Version", StringComparison.OrdinalIgnoreCase))
            {
                headerIndex = i;
                hasSourceColumn = probe.Contains("Source", StringComparison.OrdinalIgnoreCase);
                break;
            }
        }

        if (headerIndex < 0)
        {
            return rows;
        }

        // Skip the dashed underline.
        var start = headerIndex + 1;
        if (start < lines.Length && lines[start].Trim().All(c => c == '-' || char.IsWhiteSpace(c)))
        {
            start++;
        }

        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = Separator.Split(line.Trim());
            if (parts.Length < 3)
            {
                continue;
            }

            // The first field is the display name. A name could theoretically contain runs of spaces,
            // so anchor on the first field after it that looks like a Winget package identifier.
            var idIndex = -1;
            for (var p = 1; p < parts.Length; p++)
            {
                if (PackageId.IsMatch(parts[p]))
                {
                    idIndex = p;
                    break;
                }
            }

            if (idIndex < 0 || parts.Length <= idIndex + 1)
            {
                continue;
            }

            var name = string.Join("  ", parts.Take(idIndex)).Trim();
            var id = parts[idIndex].Trim();
            var version = NormalizeUnknown(parts[idIndex + 1]);
            var available = parts.Length > idIndex + 2 ? NormalizeUnknown(parts[idIndex + 2]) : string.Empty;
            var source = parts.Length > idIndex + 3 ? parts[idIndex + 3].Trim() : "winget";

            if (hasSourceColumn && !source.Equals("winget", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.Length > 0)
            {
                rows.Add(new WingetRow(name, id, version, available));
            }
        }

        return rows;
    }

    private static string NormalizeUnknown(string value)
    {
        var text = value.Trim();
        return text.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || text.Equals("未知", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : text;
    }
}
