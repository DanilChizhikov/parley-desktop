namespace Parley.Desktop.Chat.Usage;

internal static class ModelPriceTable
{
    private static readonly ModelPrice[] Prices =
    [
        new("claude-opus-4", 15m, 75m) { CacheRead = 1.5m, CacheWrite = 18.75m },
        new("claude-sonnet-4", 3m, 15m) { CacheRead = 0.3m, CacheWrite = 3.75m },
        new("claude-3-7-sonnet", 3m, 15m) { CacheRead = 0.3m, CacheWrite = 3.75m },
        new("claude-3-5-sonnet", 3m, 15m) { CacheRead = 0.3m, CacheWrite = 3.75m },
        new("claude-haiku-4", 1m, 5m) { CacheRead = 0.1m, CacheWrite = 1.25m },
        new("claude-3-5-haiku", 0.8m, 4m) { CacheRead = 0.08m, CacheWrite = 1m },
        new("opus", 15m, 75m) { CacheRead = 1.5m, CacheWrite = 18.75m },
        new("sonnet", 3m, 15m) { CacheRead = 0.3m, CacheWrite = 3.75m },
        new("haiku", 1m, 5m) { CacheRead = 0.1m, CacheWrite = 1.25m },
        new("gpt-5-mini", 0.25m, 2m) { CacheRead = 0.025m },
        new("gpt-5-nano", 0.05m, 0.4m) { CacheRead = 0.005m },
        new("gpt-5", 1.25m, 10m) { CacheRead = 0.125m },
        new("gpt-4.1-mini", 0.4m, 1.6m) { CacheRead = 0.1m },
        new("gpt-4.1", 2m, 8m) { CacheRead = 0.5m },
        new("gpt-4o-mini", 0.15m, 0.6m) { CacheRead = 0.075m },
        new("gpt-4o", 2.5m, 10m) { CacheRead = 1.25m },
        new("o4-mini", 1.1m, 4.4m) { CacheRead = 0.275m },
        new("o3", 2m, 8m) { CacheRead = 0.5m },
        new("codex-mini", 1.5m, 6m) { CacheRead = 0.375m },
    ];

    internal static ModelPrice? Find(string? model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        var name = model.Trim().ToLowerInvariant();
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        for (var index = 0; index < Prices.Length; index++)
        {
            if (name.StartsWith(Prices[index].Prefix, StringComparison.Ordinal))
            {
                return Prices[index];
            }
        }

        return null;
    }
}
