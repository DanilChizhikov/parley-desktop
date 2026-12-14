namespace Parley.Desktop.Configuration;

internal sealed record McpServerDraft(string Name, bool Remote, string Address)
{
    internal string Arguments { get; init; } = string.Empty;
    internal IReadOnlyList<McpVariable> Variables { get; init; } = [];
    internal bool EnableInNewChats { get; init; } = true;
}
