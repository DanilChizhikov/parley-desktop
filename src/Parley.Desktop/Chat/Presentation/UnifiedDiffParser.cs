using System.Text.RegularExpressions;

namespace Parley.Desktop.Chat.Presentation;

internal static partial class UnifiedDiffParser
{
    internal static bool LooksLikeDiff(string? text) =>
        !string.IsNullOrEmpty(text) && (text.StartsWith("@@ ", StringComparison.Ordinal) || text.Contains("\n@@ ", StringComparison.Ordinal));

    internal static DiffDocument Parse(string? text)
    {
        var lines = LineDiff.Split(text);
        var result = new List<DiffLine>();
        var oldNumber = 0;
        var newNumber = 0;
        var inHunk = false;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                inHunk = true;
                var match = HunkHeader().Match(line);
                oldNumber = match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
                newNumber = match.Success ? int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
                result.Add(new DiffLine(DiffLineKind.Hunk, line, 0, 0));
            }
            else if (line.StartsWith("diff ", StringComparison.Ordinal))
            {
                inHunk = false;
            }
            else if (!inHunk && (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal)) ||
                line.StartsWith("index ", StringComparison.Ordinal) ||
                line.StartsWith("\\ No newline", StringComparison.Ordinal))
            {
                continue;
            }
            else if (line.StartsWith('+'))
            {
                result.Add(new DiffLine(DiffLineKind.Added, line[1..], 0, newNumber++));
            }
            else if (line.StartsWith('-'))
            {
                result.Add(new DiffLine(DiffLineKind.Removed, line[1..], oldNumber++, 0));
            }
            else if (result.Count > 0 || line.Length > 0)
            {
                var content = line.StartsWith(' ') ? line[1..] : line;
                result.Add(new DiffLine(DiffLineKind.Context, content, oldNumber++, newNumber++));
            }
        }

        while (result.Count > 0 && result[^1] is { Kind: DiffLineKind.Context, Text.Length: 0 })
        {
            result.RemoveAt(result.Count - 1);
        }

        return DiffDocument.From(result);
    }

    [GeneratedRegex(@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@")]
    private static partial Regex HunkHeader();
}
