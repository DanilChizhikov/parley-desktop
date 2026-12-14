namespace Parley.Desktop.Chat.Usage;

internal static class CostCalculator
{
    private const decimal Million = 1_000_000m;

    internal static decimal? Estimate(ChatTokenTurn turn)
    {
        if (!turn.MetricsReported || ModelPriceTable.Find(turn.Model) is not { } price)
        {
            return null;
        }

        var input = turn.Input * price.Input;
        var output = (turn.Output + turn.Reasoning) * price.Output;
        var read = turn.CacheRead * (price.CacheRead ?? price.Input);
        var write = turn.CacheWrite * (price.CacheWrite ?? price.Input);
        return (input + output + read + write) / Million;
    }
}
