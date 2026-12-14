namespace Parley.Desktop.Configuration;

internal sealed record McpImportEntry(string Name, McpServerDraft? Draft, string? Error)
{
    internal IReadOnlyList<string> EnvironmentNames { get; init; } = [];
}
