namespace Parley.Desktop.Chat.Usage;

internal sealed record ModelPrice(string Prefix, decimal Input, decimal Output)
{
    internal decimal? CacheRead { get; init; }
    internal decimal? CacheWrite { get; init; }
}
