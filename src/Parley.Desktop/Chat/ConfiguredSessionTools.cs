using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Chat;

internal sealed class ConfiguredSessionTools(
    DesktopSessionTools builtIn, SkillCatalog skills, (SessionCapabilitySnapshot Snapshot, McpHub? Mcp, IReadOnlyList<string> Disabled, UnityDiagnosticTools? Diagnostics) configuration)
    : IToolProvider, IBoundedToolExecutor
{
    internal const string LoadSkill = "load_skill";

    private static readonly ToolDefinition Skill = new(LoadSkill, "Load a configured skill by name.",
        """{"type":"object","properties":{"name":{"type":"string"},"arguments":{"type":"string"}},"required":["name"],"additionalProperties":false}""")
    { Effect = ToolEffect.Read };

    public IReadOnlyList<ToolDefinition> Tools { get; } = builtIn.Tools
        .Concat(configuration.Snapshot.Tools.Contains(LoadSkill, StringComparer.Ordinal) ? [Skill] : [])
        .Concat(configuration.Diagnostics?.Tools ?? [])
        .Concat(configuration.Mcp?.Tools ?? []).ToArray();

    public bool ValidateArguments(ToolCall call) => call.Name == LoadSkill
        ? ReadInvocation(call) is { } skill && !configuration.Disabled.Contains(skill.Name, StringComparer.Ordinal)
        : UnityDiagnosticTools.Owns(call.Name) && configuration.Diagnostics is { } diagnostics
            ? diagnostics.ValidateArguments(call)
            : configuration.Mcp?.ValidateArguments(call) == true || builtIn.ValidateArguments(call);

    public ValueTask<ToolCompleted> ExecuteAsync(BoundedToolInvocation invocation, CancellationToken cancellationToken)
    {
        if (invocation.Call.Name == LoadSkill)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var selected = ReadInvocation(invocation.Call);
            if (selected is not null && !configuration.Disabled.Contains(selected.Name, StringComparer.Ordinal))
            {
                try
                {
                    var content = skills.PreparePrompt(string.Empty, selected, configuration.Snapshot);
                    return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, content));
                }
                catch (AgentBackendException)
                {
                }
            }

            return ValueTask.FromResult(new ToolCompleted(invocation.Call.Id, "The selected skill is unavailable in this session.", true));
        }

        if (UnityDiagnosticTools.Owns(invocation.Call.Name) && configuration.Diagnostics is { } diagnostics)
        {
            return diagnostics.ExecuteAsync(invocation, cancellationToken);
        }

        return configuration.Mcp?.ValidateArguments(invocation.Call) == true
            ? configuration.Mcp.ExecuteAsync(invocation, cancellationToken)
            : builtIn.ExecuteAsync(invocation, cancellationToken);
    }

    private static SkillInvocation? ReadInvocation(ToolCall call)
    {
        var arguments = JObject.Parse(call.ArgumentsJson);
        return arguments["name"] is JValue { Value: string { Length: > 0 } name } &&
            (arguments["arguments"] is null or JValue { Value: string })
            ? new SkillInvocation(name, (string?)arguments["arguments"] ?? string.Empty)
            : null;
    }
}
