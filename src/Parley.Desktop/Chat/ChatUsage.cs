using System.Xml.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ChatUsage
{
    private readonly Dictionary<Guid, (long Input, long Output, long CacheRead, long CacheWrite, long Reasoning)> _turns = [];
    private readonly Dictionary<Guid, string> _models = [];
    private readonly Dictionary<(Guid Turn, string Id), (string Tool, int Characters)> _toolResults = [];

    internal ContextUsageReported? Context { get; private set; }
    internal long PeakContext { get; private set; }
    internal PlanLimitsReported? Limits { get; set; }
    internal long Input => _turns.Values.Sum(turn => turn.Input);
    internal long Output => _turns.Values.Sum(turn => turn.Output);
    internal long Reasoning => _turns.Values.Sum(turn => turn.Reasoning);
    internal long CacheRead => _turns.Values.Sum(turn => turn.CacheRead);
    internal long CacheWrite => _turns.Values.Sum(turn => turn.CacheWrite);

    internal IEnumerable<(string Model, long Tokens)> ByModel => _turns.Where(pair => _models.ContainsKey(pair.Key))
        .GroupBy(pair => _models[pair.Key]).Select(group => (group.Key, group.Sum(pair => pair.Value.Input + pair.Value.Output)));

    internal IEnumerable<ChatTokenTurn> Turns => _turns.Keys.Select(id => ReadTurn(id)!);

    internal IEnumerable<(string Tool, int Characters)> LargestToolResults => _toolResults.Values.OrderByDescending(entry => entry.Characters).Take(5);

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

    internal void SetContext(ContextUsageReported context)
    {
        Context = context;
        PeakContext = Math.Max(PeakContext, context.UsedTokens);
    }

    internal void SetToolResult((Guid Turn, string Id) call, string tool, int characters) => _toolResults[call] = (tool, characters);

    internal ChatTokenTurn? ReadTurn(Guid id)
    {
        if (!_turns.TryGetValue(id, out var totals))
        {
            return null;
        }

        var model = _models.GetValueOrDefault(id, string.Empty);
        return new ChatTokenTurn(id, model)
        {
            Input = totals.Input, Output = totals.Output, CacheRead = totals.CacheRead,
            CacheWrite = totals.CacheWrite, Reasoning = totals.Reasoning, PeakContext = PeakContext
        };
    }

    internal void Restore(ChatTokenTurn turn)
    {
        _turns[turn.Id] = (turn.Input, turn.Output, turn.CacheRead, turn.CacheWrite, turn.Reasoning);
        SetModel(turn.Id, turn.Model);
        PeakContext = Math.Max(PeakContext, turn.PeakContext);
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
        var results = LargestToolResults.Select(result => new XElement("tool", new XAttribute("name", result.Tool), new XAttribute("characters", result.Characters)));
        var report = new XElement("usage", new XAttribute("input", Input), new XAttribute("output", Output),
            new XAttribute("peakContext", PeakContext), turns, new XElement("largestToolResults", results));
        return report.ToString();
    }
}
