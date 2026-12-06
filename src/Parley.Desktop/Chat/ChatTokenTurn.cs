namespace Parley.Desktop.Chat;

internal sealed record ChatTokenTurn(Guid Id, string Model)
{
    public long Input { get; init; }
    public long Output { get; init; }
    public long CacheRead { get; init; }
    public long CacheWrite { get; init; }
    public long Reasoning { get; init; }
    public long PeakContext { get; init; }
    public bool MetricsReported { get; init; } = true;
    public decimal? Cost { get; init; }
}
