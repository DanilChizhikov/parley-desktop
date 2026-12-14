namespace Parley.Desktop.Chat.Blocks;

internal sealed record TranscriptContext(string? Root)
{
    internal Action<ChatLine>? Handoff { get; init; }
    internal Action<ChatFileLink>? OpenFile { get; init; }
}
