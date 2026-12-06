using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class DesktopSessionTools(Action<ChatDelegation>? delegateTask = null) : IToolProvider, IBoundedToolExecutor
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

    private static readonly ToolDefinition DelegationTool = new(DelegateTask,
        "Queue a task for a worker or reviewer after this turn. The user approves the handoff.",
        """{"type":"object","properties":{"role":{"type":"string","enum":["worker","reviewer"]},"prompt":{"type":"string"}},"required":["role","prompt"],"additionalProperties":false}""")
    { Effect = ToolEffect.UserInput };

    public IReadOnlyList<ToolDefinition> Tools { get; } = delegateTask is null ? BaseTools : [.. BaseTools, DelegationTool];

    public bool ValidateArguments(ToolCall call)
    {
        var arguments = JObject.Parse(call.ArgumentsJson);
        return call.Name switch
        {
            DescribeSession => arguments.Count == 0,
            AskUser => arguments.Count == 1 && arguments["question"] is JValue { Value: string { Length: > 0 and <= 4096 } },
            DelegateTask => delegateTask is not null && ChatDelegation.Parse(arguments) is not null,
            _ => false
        };
    }

    public ValueTask<ToolCompleted> ExecuteAsync(BoundedToolInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (invocation.Call.Name == DelegateTask)
        {
            var arguments = JObject.Parse(invocation.Call.ArgumentsJson);
            var request = ChatDelegation.Parse(arguments);
            if (invocation.Mode == PermissionMode.Plan || request is null || delegateTask is null)
            {
                return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "Delegation is unavailable in this turn.", true));
            }

            delegateTask(request);
            return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "The approved task will start after this turn."));
        }

        var payload = invocation.Call.Name == AskUser
            ? invocation.ApprovalMessage ?? "No answer provided."
            : JsonConvert.SerializeObject(invocation.Session);
        var result = new ToolCompleted(invocation.Call.Id, payload);
        return ValueTask.FromResult(result);
    }
}
