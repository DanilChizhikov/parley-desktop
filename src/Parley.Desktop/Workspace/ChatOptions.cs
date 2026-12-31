namespace Parley.Desktop.Workspace;

internal sealed record ChatOptions
{
    public IReadOnlyList<string> DisabledServers { get; init; } = [];
    public IReadOnlyList<string> DisabledSkills { get; init; } = [];
    public IReadOnlyList<string> AutoSkills { get; init; } = [];
    public PlanningStyle Planning { get; init; }
    public IReadOnlyList<string> DisabledClaudeSkills { get; init; } = [];

    internal bool Matches(ChatOptions other)
    {
        var servers = DisabledServers.ToHashSet(StringComparer.Ordinal);
        var skills = DisabledSkills.ToHashSet(StringComparer.Ordinal);
        return Planning == other.Planning && servers.SetEquals(other.DisabledServers) && skills.SetEquals(other.DisabledSkills) &&
            DisabledClaudeSkills.ToHashSet(StringComparer.Ordinal).SetEquals(other.DisabledClaudeSkills) &&
            AutoSkills.SequenceEqual(other.AutoSkills, StringComparer.Ordinal);
    }
}
