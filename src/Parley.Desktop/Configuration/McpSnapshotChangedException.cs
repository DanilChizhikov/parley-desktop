namespace Parley.Desktop.Configuration;

internal sealed class McpSnapshotChangedException() : IOException("The MCP configuration changed during import.");
