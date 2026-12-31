using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Desktop.Chat.Lead;

namespace Parley.Desktop.Chat;

internal sealed class DesktopSessionTools(
    (Action<ChatDelegation> Submit, IReadOnlyList<string> Targets)? delegation = null, LeadPlanCapture? lead = null,
    FolderTools? folders = null) : IToolProvider, IBoundedToolExecutor
{
    internal const string DescribeSession = "describe_session";
    internal const string AskUser = "ask_user";
    internal const string DelegateTask = "delegate_task";
    internal const string SubmitLeadPlan = "submit_lead_plan";

    private static readonly ToolDefinition LeadPlanTool = new(SubmitLeadPlan,
        "Submit one dependency-aware plan for Parley to dispatch after the lead turn finishes.",
        """{"type":"object","properties":{"tasks":{"type":"array","minItems":1,"maxItems":12,"items":{"type":"object","properties":{"key":{"type":"string"},"title":{"type":"string"},"brief":{"type":"string"},"role":{"type":"string"},"readOnly":{"type":"boolean"},"files":{"type":"array","items":{"type":"string"}},"dependsOn":{"type":"array","items":{"type":"string"}}},"required":["key","title","brief","role","readOnly","files","dependsOn"],"additionalProperties":false}}},"required":["tasks"],"additionalProperties":false}""")
        { Effect = ToolEffect.UserInput };

    private static readonly ToolDefinition[] BaseTools =
    [
        new(DescribeSession, "Describe the current Parley session.",
            """{"type":"object","properties":{},"additionalProperties":false}""") { Effect = ToolEffect.Read },
        new(AskUser, "Ask the user one question.",
            """{"type":"object","properties":{"question":{"type":"string"}},"required":["question"],"additionalProperties":false}""")
            { Effect = ToolEffect.UserInput }
    ];

    public IReadOnlyList<ToolDefinition> Tools { get; } = Definitions(delegation, lead, folders);

    private static IReadOnlyList<ToolDefinition> Definitions(
        (Action<ChatDelegation> Submit, IReadOnlyList<string> Targets)? delegation, LeadPlanCapture? lead, FolderTools? folders)
    {
        ToolDefinition[] tools = lead is not null ? [.. BaseTools, LeadPlanTool]
            : delegation is { } route ? [.. BaseTools, DescribeDelegation(route.Targets)] : BaseTools;
        return folders is null ? tools : [.. tools, .. FolderTools.Definitions];
    }

    public bool ValidateArguments(ToolCall call)
    {
        if (FolderTools.Owns(call.Name))
            return folders is not null && FolderTools.Valid(call);
        var arguments = JObject.Parse(call.ArgumentsJson);
        return call.Name switch
        {
            DescribeSession => arguments.Count == 0,
            AskUser => arguments.Count == 1 && arguments["question"] is JValue { Value: string { Length: > 0 and <= 4096 } },
            SubmitLeadPlan => lead?.Validate(call) == true,
            DelegateTask => delegation is { } route && ChatDelegation.Parse(arguments, route.Targets) is not null,
            _ => false
        };
    }

    public ValueTask<ToolCompleted> ExecuteAsync(BoundedToolInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (folders is not null && FolderTools.Owns(invocation.Call.Name))
            return folders.RunAsync(invocation.Call, invocation.Mode, cancellationToken);
        if (invocation.Call.Name == SubmitLeadPlan)
        {
            var planResult = invocation.Mode is not (PermissionMode.Plan or PermissionMode.DontAsk) && lead is not null
                ? lead.Submit(invocation.Call) : new ToolCompleted(invocation.Call.Id, "Lead delegation is unavailable in this permission mode.", true);
            return ValueTask.FromResult(planResult);
        }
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
