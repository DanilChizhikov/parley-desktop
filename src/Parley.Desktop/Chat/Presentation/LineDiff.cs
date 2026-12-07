namespace Parley.Desktop.Chat.Presentation;

internal static class LineDiff
{
    private const int MaxEditDistance = 1000;
    private const int Context = 3;

    internal static string[] Split(string? text) =>
        string.IsNullOrEmpty(text) ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    internal static DiffDocument Compare(string? before, string? after)
    {
        var oldLines = Split(before);
        var newLines = Split(after);
        var lines = Compute(oldLines, newLines);
        var hunks = Hunks(lines);
        return DiffDocument.From(hunks);
    }

    internal static List<DiffLine> Compute(string[] oldLines, string[] newLines)
    {
        var prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length && oldLines[prefix] == newLines[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldLines.Length - prefix && suffix < newLines.Length - prefix &&
            oldLines[oldLines.Length - 1 - suffix] == newLines[newLines.Length - 1 - suffix])
        {
            suffix++;
        }

        var result = new List<DiffLine>();
        for (var index = 0; index < prefix; index++)
        {
            result.Add(new DiffLine(DiffLineKind.Context, oldLines[index], index + 1, index + 1));
        }

        var left = new ArraySegment<string>(oldLines, prefix, oldLines.Length - prefix - suffix);
        var right = new ArraySegment<string>(newLines, prefix, newLines.Length - prefix - suffix);
        var oldIndex = prefix;
        var newIndex = prefix;
        var operations = Myers(left, right);
        for (var index = 0; index < operations.Count; index++)
        {
            switch (operations[index])
            {
                case DiffLineKind.Context:
                    result.Add(new DiffLine(DiffLineKind.Context, oldLines[oldIndex], ++oldIndex, ++newIndex));
                    break;
                case DiffLineKind.Removed:
                    result.Add(new DiffLine(DiffLineKind.Removed, oldLines[oldIndex], ++oldIndex, 0));
                    break;
                default:
                    result.Add(new DiffLine(DiffLineKind.Added, newLines[newIndex], 0, ++newIndex));
                    break;
            }
        }

        for (var index = 0; index < suffix; index++)
        {
            result.Add(new DiffLine(DiffLineKind.Context, oldLines[oldIndex], ++oldIndex, ++newIndex));
        }

        return result;
    }

    internal static List<DiffLine> Hunks(List<DiffLine> lines)
    {
        var result = new List<DiffLine>();
        var lastChange = int.MinValue;
        var emittedUntil = -1;
        for (var index = 0; index < lines.Count; index++)
        {
            if (lines[index].Kind == DiffLineKind.Context)
            {
                continue;
            }

            var start = Math.Max(0, index - Context);
            if (lastChange == int.MinValue || start > lastChange + Context + 1)
            {
                if (lastChange != int.MinValue)
                {
                    Append(result, lines, (emittedUntil + 1, Math.Min(lines.Count - 1, lastChange + Context)));
                }

                var first = lines[start];
                var header = $"@@ -{Math.Max(first.OldNumber, 1)} +{Math.Max(first.NewNumber, 1)} @@";
                result.Add(new DiffLine(DiffLineKind.Hunk, header, 0, 0));
                emittedUntil = start - 1;
            }

            Append(result, lines, (emittedUntil + 1, index));
            emittedUntil = index;
            lastChange = index;
        }

        if (lastChange != int.MinValue)
        {
            Append(result, lines, (emittedUntil + 1, Math.Min(lines.Count - 1, lastChange + Context)));
        }

        return result;
    }

    private static void Append(List<DiffLine> target, List<DiffLine> source, (int From, int To) range)
    {
        for (var index = range.From; index <= range.To; index++)
        {
            target.Add(source[index]);
        }
    }

    private static List<DiffLineKind> Replace(int deleted, int inserted)
    {
        var operations = new List<DiffLineKind>(deleted + inserted);
        for (var index = 0; index < deleted; index++)
        {
            operations.Add(DiffLineKind.Removed);
        }

        for (var index = 0; index < inserted; index++)
        {
            operations.Add(DiffLineKind.Added);
        }

        return operations;
    }

    private static List<DiffLineKind> Myers(ArraySegment<string> left, ArraySegment<string> right)
    {
        var n = left.Count;
        var m = right.Count;
        if (n == 0 || m == 0 || n + m > MaxEditDistance * 16)
        {
            return Replace(n, m);
        }

        var max = Math.Min(n + m, MaxEditDistance);
        var offset = max;
        var v = new int[2 * max + 2];
        var trace = new List<int[]>();
        var finalD = -1;
        for (var d = 0; d <= max && finalD < 0; d++)
        {
            trace.Add((int[])v.Clone());
            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && left[x] == right[y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m)
                {
                    finalD = d;
                    break;
                }
            }
        }

        if (finalD < 0)
        {
            return Replace(n, m);
        }

        var operations = new List<DiffLineKind>();
        var cx = n;
        var cy = m;
        for (var d = finalD; d >= 0; d--)
        {
            var previous = trace[d];
            var k = cx - cy;
            var previousK = k == -d || (k != d && previous[offset + k - 1] < previous[offset + k + 1]) ? k + 1 : k - 1;
            var previousX = d == 0 ? 0 : previous[offset + previousK];
            var previousY = d == 0 ? 0 : previousX - previousK;
            while (cx > previousX && cy > previousY)
            {
                operations.Add(DiffLineKind.Context);
                cx--;
                cy--;
            }

            if (d > 0)
            {
                if (cx == previousX)
                {
                    operations.Add(DiffLineKind.Added);
                    cy--;
                }
                else
                {
                    operations.Add(DiffLineKind.Removed);
                    cx--;
                }
            }
        }

        operations.Reverse();
        return operations;
    }
}
