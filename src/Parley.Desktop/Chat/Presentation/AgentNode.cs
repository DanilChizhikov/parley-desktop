namespace Parley.Desktop.Chat.Presentation;

internal sealed record AgentNode(string Id, string? ParentId, string Title)
{
    internal string Type { get; init; } = string.Empty;
    internal ToolRunStatus Status { get; init; } = ToolRunStatus.Running;
    internal string? Prompt { get; init; }
    internal string? Result { get; init; }
    internal IReadOnlyList<ChatLine> Activity { get; init; } = [];
    internal int ToolCalls { get; init; }
    internal string? LastTool { get; init; }
}
