using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class DesktopSessionTools(
    (Action<ChatDelegation> Submit, IReadOnlyList<string> Targets)? delegation = null) : IToolProvider, IBoundedToolExecutor
{
    internal const string DescribeSession = "describe_session";
    internal const string AskUser = "ask_user";
    internal const string DelegateTask = "delegate_task";

    private static readonly ToolDefinition[] BaseTools =
    [
        new(DescribeSession, "Describe the current Parley session.",
            """{"type":"object","properties":{},"additionalProperties":false}""") { Effect = ToolEffect.Read },
        new(AskUser, "Ask the user one question.",
            """{"type":"object","properties":{"question":{"type":"string"}},"required":["question"],"additionalProperties":false}""")
            { Effect = ToolEffect.UserInput }
    ];

    public IReadOnlyList<ToolDefinition> Tools { get; } = delegation is { } route
        ? [.. BaseTools, DescribeDelegation(route.Targets)] : BaseTools;

    public bool ValidateArguments(ToolCall call)
    {
        var arguments = JObject.Parse(call.ArgumentsJson);
        return call.Name switch
        {
            DescribeSession => arguments.Count == 0,
            AskUser => arguments.Count == 1 && arguments["question"] is JValue { Value: string { Length: > 0 and <= 4096 } },
            DelegateTask => delegation is { } route && ChatDelegation.Parse(arguments, route.Targets) is not null,
            _ => false
        };
    }

    public ValueTask<ToolCompleted> ExecuteAsync(BoundedToolInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (invocation.Call.Name == DelegateTask)
        {
            if (invocation.Mode == PermissionMode.Plan || delegation is not { } route)
            {
                return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "Delegation is unavailable in this turn.", true));
            }

            var arguments = JObject.Parse(invocation.Call.ArgumentsJson);
            var request = ChatDelegation.Parse(arguments, route.Targets);
            if (request is null)
            {
                return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "The selected role is unavailable.", true));
            }

            route.Submit(request);
            return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "The approved task will start after this turn."));
        }

        var payload = invocation.Call.Name == AskUser
            ? invocation.ApprovalMessage ?? "No answer provided."
            : JsonConvert.SerializeObject(invocation.Session);
        var result = new ToolCompleted(invocation.Call.Id, payload);
        return ValueTask.FromResult(result);
    }

    private static ToolDefinition DescribeDelegation(IReadOnlyList<string> targets)
    {
        var schema = new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["role"] = new JObject { ["type"] = "string", ["enum"] = new JArray(targets) },
                ["prompt"] = new JObject { ["type"] = "string" }
            },
            ["required"] = new JArray("role", "prompt"),
            ["additionalProperties"] = false
        };
        var arguments = schema.ToString(Formatting.None);
        return new ToolDefinition(DelegateTask, "Queue a task for an allowed role after this turn.", arguments)
        {
            Effect = ToolEffect.UserInput
        };
    }
}
