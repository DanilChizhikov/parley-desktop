using System.Text.Json.Serialization;

namespace Parley.Desktop.Chat;

internal sealed record ChatTodo(string Text, ChatTodoStatus Status, string? ActiveText = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClaudeTaskId { get; init; }

    internal static ChatTodoStatus ReadStatus(string? value) => value switch
    {
        "completed" => ChatTodoStatus.Completed,
        "in_progress" or "inProgress" => ChatTodoStatus.InProgress,
        "pending" => ChatTodoStatus.Pending,
        _ => ChatTodoStatus.None
    };
}
