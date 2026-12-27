using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat.Lead;

internal sealed class LeadPlanCapture(Guid request, IReadOnlyList<LeadTaskEntry> existing, bool allowed)
{
    private readonly object _gate = new();
    private IReadOnlyList<LeadTaskEntry>? _plan;
    private bool _closed;
    private int _attempted;
    internal Guid Request => request;
    internal bool Attempted => Volatile.Read(ref _attempted) != 0;
    internal void RecordAttempt()
    {
        lock (_gate)
        {
            if (!_closed)
            {
                Volatile.Write(ref _attempted, 1);
            }
        }
    }

    internal bool Allowed { get; } = allowed;
    internal IReadOnlyList<LeadTaskEntry>? Plan => Volatile.Read(ref _plan);

    internal bool Validate(ToolCall call)
    {
        RecordAttempt();
        lock (_gate)
        {
            return Allowed && !_closed && _plan is null && Parse(call) is not null;
        }
    }

    internal void Close()
    {
        lock (_gate)
        {
            _closed = true;
        }
    }

    internal ToolCompleted Submit(ToolCall call)
    {
        RecordAttempt();
        var parsed = Allowed ? Parse(call) : null;
        bool accepted;
        lock (_gate)
        {
            accepted = !_closed && parsed is not null && _plan is null;
            if (accepted)
            {
                Volatile.Write(ref _plan, parsed);
            }
        }
        return new ToolCompleted(call.Id, accepted ? "Plan accepted for dispatch after this lead turn completes." :
            "The plan is invalid, unavailable, or already submitted.", !accepted);
    }

    private IReadOnlyList<LeadTaskEntry>? Parse(ToolCall call)
    {
        try
        {
            if (call.ArgumentsJson.Length > 250000)
            {
                return null;
            }
            var arguments = JObject.Parse(call.ArgumentsJson);
            if (arguments.Count != 1 || arguments["tasks"] is not JArray tasks)
            {
                return null;
            }
            string[] required = ["key", "title", "brief", "role", "readOnly", "files", "dependsOn"];
            if (tasks.Any(item => item is not JObject task || task.Count != required.Length || required.Any(name => task[name] is null)))
            {
                return null;
            }
            return LeadPlan.Parse(tasks.ToString(Formatting.None), (request, existing));
        }
        catch (Exception error) when (error is JsonException or System.Text.Json.JsonException or InvalidDataException)
        {
            return null;
        }
    }
}
