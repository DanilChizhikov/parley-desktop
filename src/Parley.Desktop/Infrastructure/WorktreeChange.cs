namespace Parley.Desktop.Infrastructure;

internal sealed record WorktreeChange(string Path, char Status)
{
    internal int? Added { get; init; }
    internal int? Removed { get; init; }
}
