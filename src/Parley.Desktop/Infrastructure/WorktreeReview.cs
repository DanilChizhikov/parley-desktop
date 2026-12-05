namespace Parley.Desktop.Infrastructure;

internal sealed record WorktreeReview
{
    internal required string MainRoot { get; init; }
    internal string? Target { get; init; }
    internal required string MainHead { get; init; }
    internal required string SessionHead { get; init; }
    internal required string Tree { get; init; }
    internal required string Comparison { get; init; }
    internal required IReadOnlyList<WorktreeChange> Changes { get; init; }
}
