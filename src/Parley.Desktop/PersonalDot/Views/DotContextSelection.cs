namespace Parley.Desktop.PersonalDot.Views;

internal sealed record DotContextSelection
{
    internal static DotContextSelection Empty { get; } = new();
    internal string? Project { get; init; }
    internal string Label { get; init; } = "Message only";
    internal string Brief { get; init; } = "";
    internal IReadOnlyList<DotAttachment> Files { get; init; } = [];
}
