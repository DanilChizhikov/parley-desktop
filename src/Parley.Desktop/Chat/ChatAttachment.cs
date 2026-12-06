using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed record ChatAttachment(string Name, string? Text, TurnImage? Image)
{
    internal byte[]? Thumbnail { get; init; }
}
