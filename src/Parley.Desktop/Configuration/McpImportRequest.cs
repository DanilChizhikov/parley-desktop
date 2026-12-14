namespace Parley.Desktop.Configuration;

internal sealed record McpImportRequest(bool Project, string Snapshot, IReadOnlyList<McpServerDraft> Servers);
