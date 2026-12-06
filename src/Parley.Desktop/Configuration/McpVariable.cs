namespace Parley.Desktop.Configuration;

internal sealed record McpVariable(string Name, string Value, bool Secret)
{
    internal string? SecretReference { get; init; }
}
