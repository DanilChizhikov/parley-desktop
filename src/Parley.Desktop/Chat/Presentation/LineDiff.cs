using Parley.Core.Diffs;
using CoreDiff = Parley.Core.Diffs.LineDiff;

namespace Parley.Desktop.Chat.Presentation;

internal static class LineDiff
{
    internal static string[] Split(string? text) => CoreDiff.Split(text);

    internal static DiffDocument Compare(string? before, string? after)
    {
        var oldLines = Split(before);
        var newLines = Split(after);
        var lines = CoreDiff.Compute(oldLines, newLines);
        var ranges = CoreDiff.Hunks(lines, line => line.Kind != ChangeKind.Context);
        var result = new List<DiffLine>();
        for (var i = 0; i < ranges.Count; i++)
        {
            var (start, end) = ranges[i];
            var first = lines[start];
            var header = $"@@ -{Math.Max(first.OldNumber, 1)} +{Math.Max(first.NewNumber, 1)} @@";
            var heading = new DiffLine(DiffLineKind.Hunk, header, 0, 0);
            result.Add(heading);
            for (var index = start; index <= end; index++)
            {
                var change = lines[index];
                var kind = change.Kind switch
                {
                    ChangeKind.Added => DiffLineKind.Added,
                    ChangeKind.Removed => DiffLineKind.Removed,
                    _ => DiffLineKind.Context
                };
                var line = new DiffLine(kind, change.Text, change.OldNumber, change.NewNumber);
                result.Add(line);
            }
        }

        return DiffDocument.From(result);
    }
}
