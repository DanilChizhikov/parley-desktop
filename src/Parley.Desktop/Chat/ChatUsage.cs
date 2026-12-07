using System.Xml.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ChatUsage
{
    private readonly Dictionary<Guid, (long Input, long Output, long CacheRead, long CacheWrite, long Reasoning)> _turns = [];
    private readonly Dictionary<Guid, string> _models = [];
    private readonly Dictionary<Guid, Dictionary<string, ChatToolUsage>> _toolResults = [];
    private readonly Dictionary<Guid, decimal> _costs = [];

    internal ContextUsageReported? Context { get; private set; }
    internal long PeakContext { get; private set; }
    internal PlanLimitsReported? Limits { get; set; }
    internal long Input => _turns.Values.Sum(turn => turn.Input);
    internal long Output => _turns.Values.Sum(turn => turn.Output);
    internal long Reasoning => _turns.Values.Sum(turn => turn.Reasoning);
    internal long CacheRead => _turns.Values.Sum(turn => turn.CacheRead);
    internal long CacheWrite => _turns.Values.Sum(turn => turn.CacheWrite);
    internal int ToolRevision { get; private set; }
    internal bool FreeOfCharge { get; set; }

    internal IEnumerable<(string Model, long Tokens)> ByModel => _turns.Where(pair => _models.ContainsKey(pair.Key))
        .GroupBy(pair => _models[pair.Key]).Select(group => (group.Key, group.Sum(pair => pair.Value.Input + pair.Value.Output)));

    internal IEnumerable<ChatTokenTurn> Turns => _models.Keys.Union(_turns.Keys).Union(_toolResults.Keys)
        .Select(ReadTurn).OfType<ChatTokenTurn>();

    internal IEnumerable<ChatToolUsage> LargestToolResults => _toolResults.Values.SelectMany(turn => turn.Values)
        .Where(entry => entry.Characters > 0).OrderByDescending(entry => entry.Characters).Take(5);

    internal (decimal Amount, bool Estimated)? Cost
    {
        get
        {
            if (FreeOfCharge)
            {
                return _turns.Count == 0 ? null : (0m, false);
            }

            var total = 0m;
            var estimated = false;
            var known = false;
            foreach (var turn in Turns)
            {
                if (_costs.TryGetValue(turn.Id, out var reported))
                {
                    total += reported;
                    known = true;
                }
                else if (Usage.CostCalculator.Estimate(turn) is { } estimate)
                {
                    total += estimate;
                    estimated = true;
                    known = true;
                }
            }

            return known ? (total, estimated) : null;
        }
    }

    internal void AddCost(Guid id, decimal cost)
    {
        if (cost > 0)
        {
            _costs[id] = _costs.GetValueOrDefault(id) + cost;
        }
    }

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

    internal IReadOnlyCollection<ChatToolUsage> ToolsFor(Guid id) =>
        _toolResults.TryGetValue(id, out var tools) ? tools.Values : [];

    internal void SetTool((Guid Turn, string Id) call, ChatToolUsage tool)
    {
        if (!_toolResults.TryGetValue(call.Turn, out var tools))
        {
            tools = new Dictionary<string, ChatToolUsage>(StringComparer.Ordinal);
            _toolResults.Add(call.Turn, tools);
        }

        tools[call.Id] = tool;
        ToolRevision++;
    }

    internal ChatTokenTurn? ReadTurn(Guid id)
    {
        var reported = _turns.TryGetValue(id, out var totals);
        if (!reported && !_toolResults.ContainsKey(id))
        {
            return null;
        }

        var model = _models.GetValueOrDefault(id, string.Empty);
        return new ChatTokenTurn(id, model)
        {
            Input = totals.Input, Output = totals.Output, CacheRead = totals.CacheRead,
            CacheWrite = totals.CacheWrite, Reasoning = totals.Reasoning, PeakContext = PeakContext,
            MetricsReported = reported, Cost = _costs.TryGetValue(id, out var cost) ? cost : null
        };
    }

    internal void Restore(ChatTokenTurn turn)
    {
        if (turn.MetricsReported)
        {
            _turns[turn.Id] = (turn.Input, turn.Output, turn.CacheRead, turn.CacheWrite, turn.Reasoning);
        }
        SetModel(turn.Id, turn.Model);
        PeakContext = Math.Max(PeakContext, turn.PeakContext);
        if (turn.Cost is { } cost)
        {
            _costs[turn.Id] = cost;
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
        var turns = Turns.Select(turn =>
        {
            var node = new XElement("turn", new XAttribute("id", turn.Id), new XAttribute("model", turn.Model));
            if (turn.MetricsReported)
            {
                node.Add(new XAttribute("input", turn.Input), new XAttribute("output", turn.Output),
                    new XAttribute("cacheRead", turn.CacheRead), new XAttribute("cacheWrite", turn.CacheWrite),
                    new XAttribute("reasoning", turn.Reasoning));
            }

            node.Add(ToolsFor(turn.Id).Select(ExportTool));
            return node;
        });
        var results = LargestToolResults.Select(ExportTool);
        var report = new XElement("usage", new XAttribute("input", Input), new XAttribute("output", Output),
            new XAttribute("costUsd", Cost?.Amount ?? 0m),
            new XAttribute("peakContext", PeakContext), turns, new XElement("largestToolResults", results));
        return report.ToString();
    }

    private static XElement ExportTool(ChatToolUsage tool)
    {
        var node = new XElement("tool", new XAttribute("name", tool.Tool));
        if (tool.Characters is { } size)
        {
            node.Add(new XAttribute("characters", size), new XAttribute("failed", tool.Failed));
        }

        return node;
    }
}
