using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Parley.Desktop.Chat.Launch;

internal sealed class ClaudeStreamFacts
{
    private const int MaximumLine = 1024 * 1024;

    private readonly ConcurrentDictionary<string, string> _parents = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private decimal _reportedTotal;
    private decimal _takenTotal;

    internal string? ParentOf(string toolUseId) => _parents.GetValueOrDefault(toolUseId);

    internal decimal TakeCost()
    {
        lock (_gate)
        {
            var delta = Math.Max(0, _reportedTotal - _takenTotal);
            _takenTotal = _reportedTotal;
            return delta;
        }
    }

    internal void Accept(string line)
    {
        if (line.Length is 0 or > MaximumLine)
        {
            return;
        }

        var parent = line.Contains("\"parent_tool_use_id\":\"", StringComparison.Ordinal);
        var result = line.Contains("\"type\":\"result\"", StringComparison.Ordinal);
        if (!parent && !result)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (parent)
            {
                ReadParents(root);
            }

            if (result && root.TryGetProperty("total_cost_usd", out var cost) && cost.ValueKind == JsonValueKind.Number &&
                cost.TryGetDecimal(out var total))
            {
                lock (_gate)
                {
                    if (total < _reportedTotal)
                    {
                        _takenTotal = 0;
                    }

                    _reportedTotal = total;
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private void ReadParents(JsonElement root)
    {
        if (!root.TryGetProperty("parent_tool_use_id", out var parentId) || parentId.ValueKind != JsonValueKind.String ||
            parentId.GetString() is not { Length: > 0 } parent)
        {
            return;
        }

        if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("type", out var type) &&
                type.GetString() == "tool_use" && item.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } child)
            {
                _parents[child] = parent;
            }
        }
    }

    internal static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
