using System.Text.Json;
using Parley.Core;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityDiagnosticTools(UnityDiagnosticClient client, UnityDiagnosticAccess access, SessionAccess session)
    : IToolProvider, IBoundedToolExecutor
{
    internal const string Status = "unity_status";
    internal const string Performance = "unity_performance";
    internal const string Profiler = "unity_profiler_summary";
    internal const string Play = "unity_play";
    internal const string Stop = "unity_stop";

    private const string EmptySchema = """{"type":"object","properties":{},"additionalProperties":false}""";
    private static readonly IReadOnlyList<ToolDefinition> Definitions = Array.AsReadOnly<ToolDefinition>(
    [
        new(Status, "Read the connected, explicitly authorized Unity editor's play mode and available profiler frame range.", EmptySchema)
            { Effect = ToolEffect.Read },
        new(Performance, "Read current Unity memory metrics and current unscaled frame duration while playing.", EmptySchema)
            { Effect = ToolEffect.Read },
        new(Profiler, "Summarize one recorded profiler frame and thread. Reports inclusive samples from at most the first 2048 samples, not self time.",
            """{"type":"object","properties":{"frame":{"type":"integer","minimum":0,"maximum":2147483647},"thread":{"type":"integer","minimum":0,"maximum":63},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["frame"],"additionalProperties":false}""")
            { Effect = ToolEffect.Read },
        new(Play, "Request Play Mode in the authorized running Unity editor. Project scripts may have side effects. Requires approval every time.", EmptySchema)
            { Effect = ToolEffect.Diagnostic },
        new(Stop, "Request stopping Play Mode in the authorized running Unity editor. Project callbacks may have side effects. Requires approval every time.", EmptySchema)
            { Effect = ToolEffect.Diagnostic }
    ]);

    public IReadOnlyList<ToolDefinition> Tools => Definitions;

    private DiagnosticToolGrant? _grant;
    private volatile bool _retired;

    internal DiagnosticToolGrant Bind(ToolRegistry registry)
    {
        if (_grant is not null)
        {
            throw new InvalidOperationException("The Unity tools already have a grant.");
        }

        _grant = new DiagnosticToolGrant(session, registry, Play, Stop);
        return _grant;
    }

    internal void Revoke()
    {
        _retired = true;
        _grant?.Revoke();
    }

    internal static bool Owns(string name) => name is Status or Performance or Profiler or Play or Stop;

    internal static bool NeedsApproval(string name) => name is Play or Stop;

    public bool ValidateArguments(ToolCall call) => !_retired && access.IsActive && Parse(call) is not null;

    public async ValueTask<ToolCompleted> ExecuteAsync(BoundedToolInvocation invocation, CancellationToken cancellationToken)
    {
        var call = Parse(invocation.Call);
        if (call is null || _retired || !access.IsActive || invocation.Session.Id != session.Metadata.Id ||
            !string.Equals(UnityDiagnosticPaths.ProjectRoot(invocation.Session.WorkingDirectory), access.Target.Root, StringComparison.Ordinal))
        {
            return Failed(invocation.Call);
        }

        var authorized = await EnsureAuthorizedAsync(call, cancellationToken);
        if (!authorized)
        {
            return Failed(invocation.Call);
        }

        (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent) authorization =
            (token => EnsureAuthorizedAsync(call, token), () => IsAuthorized(call));
        var result = await client.ExecuteAsync(access, (call, authorization), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.IsActive)
        {
            _grant?.Revoke();
        }


        if (result is null)
        {
            return Failed(invocation.Call);
        }

        var stillAuthorized = await EnsureAuthorizedAsync(call, cancellationToken);
        return stillAuthorized
            ? new ToolCompleted(invocation.Call.Id, result.ToJsonString())
            : Failed(invocation.Call);
    }

    private async ValueTask<bool> EnsureAuthorizedAsync(UnityDiagnosticCall call, CancellationToken token)
    {
        if (!IsAuthorized(call))
        {
            return false;
        }

        await session.EnsureWritableAsync(token);
        token.ThrowIfCancellationRequested();
        return IsAuthorized(call);
    }

    private bool IsAuthorized(UnityDiagnosticCall call) =>
        !_retired && access.IsActive && session.IsWritable && (!NeedsApproval(call.Name) || _grant?.Allows(call.Name) == true);

    private static ToolCompleted Failed(ToolCall call) => new(call.Id,
        "Unity diagnostic unavailable. Check that the authorized editor, project and CLI have not changed; do not retry Play or Stop without fresh approval.", true);

    private static UnityDiagnosticCall? Parse(ToolCall call)
    {
        if (!Owns(call.Name) || call.ArgumentsJson.Length > 1024)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(call.ArgumentsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var frame = -1;
            var thread = 0;
            var limit = 20;
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (call.Name != Profiler || !seen.Add(field.Name) || field.Value.ValueKind != JsonValueKind.Number ||
                    !field.Value.TryGetInt32(out var value))
                {
                    return null;
                }

                switch (field.Name)
                {
                    case "frame" when value >= 0:
                        frame = value;
                        break;
                    case "thread" when value is >= 0 and <= 63:
                        thread = value;
                        break;
                    case "limit" when value is >= 1 and <= 50:
                        limit = value;
                        break;
                    default:
                        return null;
                }
            }

            return call.Name == Profiler && frame < 0 ? null : new UnityDiagnosticCall(call.Name, frame, thread, limit);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
