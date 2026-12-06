using System.Xml.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ChatUsage
{
    private readonly Dictionary<Guid, (long Input, long Output, long CacheRead, long CacheWrite, long Reasoning)> _turns = [];
    private readonly Dictionary<Guid, string> _models = [];

    internal ContextUsageReported? Context { get; set; }
    internal PlanLimitsReported? Limits { get; set; }
    internal long Input => _turns.Values.Sum(turn => turn.Input);
    internal long Output => _turns.Values.Sum(turn => turn.Output);

    internal IEnumerable<(string Model, long Tokens)> ByModel => _turns.Where(pair => _models.ContainsKey(pair.Key))
        .GroupBy(pair => _models[pair.Key]).Select(group => (group.Key, group.Sum(pair => pair.Value.Input + pair.Value.Output)));

    internal void ResetProvider()
    {
        Context = null;
        Limits = null;
    }

    internal void SetModel(Guid id, string name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            _models[id] = name;
        }
    }

    internal void Add(Guid id, long input, long output)
    {
        var usage = new UsageReported(input, output);
        Add(id, usage);
    }

    internal void Add(Guid id, UsageReported usage)
    {
        var prior = _turns.GetValueOrDefault(id);
        var input = usage.InputIncludesCachedTokens ? Math.Max(0, usage.InputTokens - usage.CacheReadTokens) : usage.InputTokens;
        _turns[id] = (prior.Input + input, prior.Output + usage.OutputTokens, prior.CacheRead + usage.CacheReadTokens,
            prior.CacheWrite + usage.CacheWriteTokens, prior.Reasoning + usage.ReasoningTokens);
    }

    internal string Export()
    {
        var turns = _turns.Select(pair =>
        {
            var turn = pair.Value;
            return new XElement("turn", new XAttribute("id", pair.Key), new XAttribute("model", _models.GetValueOrDefault(pair.Key, "")),
                new XAttribute("input", turn.Input),
                new XAttribute("output", turn.Output), new XAttribute("cacheRead", turn.CacheRead),
                new XAttribute("cacheWrite", turn.CacheWrite), new XAttribute("reasoning", turn.Reasoning));
        });
        var report = new XElement("usage", new XAttribute("input", Input), new XAttribute("output", Output), turns);
        return report.ToString();
    }
}
