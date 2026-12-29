using System.Text.Json;

namespace Parley.Desktop.Chat;

internal static class ClaudeTaskProjection
{
    private const int MaximumTasks = 1000;
    private const int MaximumJsonLength = 128 * 1024;
    private const int MaximumTaskText = 4096;

    internal static bool IsTaskTool(string name) => name is "TaskCreate" or "TaskUpdate" or "TaskGet" or "TaskList";

    internal static IReadOnlyList<ChatTodo>? Apply(IReadOnlyList<ChatTodo> current, string name, (string Arguments, string Result) call)
    {
        if (!IsTaskTool(name) || current.Count > MaximumTasks ||
            call.Arguments.Length > MaximumJsonLength || call.Result.Length > MaximumJsonLength)
            return null;
        try
        {
            using var input = JsonDocument.Parse(call.Arguments);
            using var output = JsonDocument.Parse(call.Result);
            if (input.RootElement.ValueKind != JsonValueKind.Object || output.RootElement.ValueKind != JsonValueKind.Object ||
                !UniqueProperties(input.RootElement) || !UniqueProperties(output.RootElement))
                return null;

            var known = new Dictionary<string, ChatTodo>(StringComparer.Ordinal);
            foreach (var task in current)
                if (task.ClaudeTaskId is { } id && !known.TryAdd(id, task))
                    return null;

            var arguments = input.RootElement;
            var result = output.RootElement;
            return name switch
            {
                "TaskCreate" => Create(known, arguments, result),
                "TaskUpdate" => Update(known, arguments, result),
                "TaskGet" => Get(known, arguments, result),
                "TaskList" => List(known, result),
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }

    private static IReadOnlyList<ChatTodo>? Create(Dictionary<string, ChatTodo> known, JsonElement arguments, JsonElement result)
    {
        if (!result.TryGetProperty("task", out var task) || task.ValueKind != JsonValueKind.Object ||
            Id(task, "id") is not { } id || Text(task, "subject") is not { } subject ||
            known.ContainsKey(id) || known.Count >= MaximumTasks)
            return null;
        var active = Text(arguments, "activeForm");
        known.Add(id, new ChatTodo(subject, ChatTodoStatus.Pending, active) { ClaudeTaskId = id });
        return known.Values.ToArray();
    }

    private static IReadOnlyList<ChatTodo>? Update(Dictionary<string, ChatTodo> known, JsonElement arguments, JsonElement result)
    {
        var id = Id(arguments, "taskId");
        if (id is null || id != Id(result, "taskId") || !known.TryGetValue(id, out var previous) ||
            !result.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True ||
            !result.TryGetProperty("updatedFields", out var fields) || fields.ValueKind != JsonValueKind.Array ||
            fields.GetArrayLength() > 32)
            return null;

        var status = Text(arguments, "status");
        var changedFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in fields.EnumerateArray())
        {
            if (field.ValueKind != JsonValueKind.String || field.GetString() is not { Length: > 0 and <= 64 } key)
                return null;
            changedFields.Add(key);
        }
        if (result.TryGetProperty("statusChange", out var change) && change.ValueKind != JsonValueKind.Null)
        {
            if (change.ValueKind != JsonValueKind.Object || Text(change, "to") != status)
                return null;
            changedFields.Add("status");
        }
        if (status == "deleted" && changedFields.Contains("status"))
        {
            known.Remove(id);
            return known.Values.ToArray();
        }

        var updated = previous;
        if (changedFields.Contains("status"))
        {
            if (Status(status) is not { } state)
                return null;
            updated = updated with { Status = state };
        }
        if (changedFields.Contains("subject"))
        {
            if (Text(arguments, "subject") is not { } subject)
                return null;
            updated = updated with { Text = subject };
        }
        if (changedFields.Contains("activeForm"))
        {
            if (!arguments.TryGetProperty("activeForm", out var active) ||
                active.ValueKind != JsonValueKind.Null && Text(arguments, "activeForm") is null)
                return null;
            updated = updated with { ActiveText = Text(arguments, "activeForm") };
        }
        known[id] = updated;
        return known.Values.ToArray();
    }

    private static IReadOnlyList<ChatTodo>? Get(Dictionary<string, ChatTodo> known, JsonElement arguments, JsonElement result)
    {
        if (Id(arguments, "taskId") is not { } id || !result.TryGetProperty("task", out var task))
            return null;
        if (task.ValueKind == JsonValueKind.Null)
        {
            if (!known.Remove(id))
                return null;
            return known.Values.ToArray();
        }
        if (task.ValueKind != JsonValueKind.Object || Id(task, "id") != id ||
            ReadTask(known, task) is not { } current || !known.ContainsKey(id) && known.Count >= MaximumTasks)
            return null;
        known[id] = current;
        return known.Values.ToArray();
    }

    private static IReadOnlyList<ChatTodo>? List(Dictionary<string, ChatTodo> known, JsonElement result)
    {
        if (!result.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array ||
            tasks.GetArrayLength() > MaximumTasks)
            return null;
        var snapshot = new Dictionary<string, ChatTodo>(StringComparer.Ordinal);
        foreach (var task in tasks.EnumerateArray())
        {
            if (task.ValueKind != JsonValueKind.Object || ReadTask(known, task) is not { ClaudeTaskId: { } id } current ||
                !snapshot.TryAdd(id, current))
                return null;
        }
        return snapshot.Values.ToArray();
    }

    private static ChatTodo? ReadTask(Dictionary<string, ChatTodo> known, JsonElement task)
    {
        if (Id(task, "id") is not { } id || Text(task, "subject") is not { } subject ||
            Status(Text(task, "status")) is not { } status)
            return null;
        var active = Text(task, "activeForm");
        if (!task.TryGetProperty("activeForm", out _) && known.TryGetValue(id, out var previous) && previous.Text == subject)
            active = previous.ActiveText;
        return new ChatTodo(subject, status, active) { ClaudeTaskId = id };
    }

    private static bool UniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || !UniqueProperties(property.Value))
                    return false;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                if (!UniqueProperties(item))
                    return false;
        return true;
    }

    private static ChatTodoStatus? Status(string? value) => value switch
    {
        "pending" => ChatTodoStatus.Pending,
        "in_progress" => ChatTodoStatus.InProgress,
        "completed" => ChatTodoStatus.Completed,
        _ => null,
    };

    private static string? Id(JsonElement value, string key)
    {
        var id = Text(value, key);
        return id is { Length: <= 128 } && !id.Any(char.IsControl) ? id : null;
    }

    private static string? Text(JsonElement value, string key)
    {
        if (!value.TryGetProperty(key, out var field) || field.ValueKind != JsonValueKind.String)
            return null;
        var text = field.GetString();
        return text is { Length: <= MaximumTaskText } && !string.IsNullOrWhiteSpace(text) ? text : null;
    }
}
