namespace Parley.Desktop.Chat.Presentation;

internal sealed record DiffDocument(IReadOnlyList<DiffLine> Lines, int Added, int Removed)
{
    internal const int MaxRows = 600;

    internal bool Truncated { get; init; }

    internal static DiffDocument Empty { get; } = new([], 0, 0);

    internal static DiffDocument From(IReadOnlyList<DiffLine> lines)
    {
        var added = 0;
        var removed = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            added += lines[index].Kind == DiffLineKind.Added ? 1 : 0;
            removed += lines[index].Kind == DiffLineKind.Removed ? 1 : 0;
        }

        var truncated = lines.Count > MaxRows;
        var shown = truncated ? lines.Take(MaxRows).ToArray() : lines;
        return new DiffDocument(shown, added, removed) { Truncated = truncated };
    }
}
