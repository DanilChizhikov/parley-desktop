using Parley.Core.Mcp;
using Parley.Core.Skills;

namespace Parley.Desktop.Configuration;

internal sealed record ProjectConfiguration(SkillCatalog Skills, McpConfiguration? Mcp, string? McpError)
{
    internal IReadOnlyList<string> Servers => Mcp?.ServerNames ?? [];
    internal McpConfigurationSnapshot? McpSnapshot { get; init; }

    /// <summary>Claude Code skills in the project's <c>.claude/skills</c>.</summary>
    internal IReadOnlyList<ClaudeProjectSkill> ClaudeSkills { get; init; } = [];
}
