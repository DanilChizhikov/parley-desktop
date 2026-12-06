namespace Parley.Desktop.Workspace;

internal sealed record ChatOptions
{
    public IReadOnlyList<string> DisabledServers { get; init; } = [];
    public IReadOnlyList<string> DisabledSkills { get; init; } = [];
    public IReadOnlyList<string> AutoSkills { get; init; } = [];
}
