namespace Parley.Desktop.Workspace;

internal sealed record ToolAllowRule(string Tool, string? Pattern)
{
    internal string Describe() => string.IsNullOrEmpty(Pattern) ? Tool : $"{Tool}({Pattern})";
}
