using System.Text.Json;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ApprovalForm(ToolCall call)
{
    internal IReadOnlyList<ApprovalQuestion> Questions { get; } = ReadQuestions(call);

    internal ApprovalDecision Answer(IReadOnlyDictionary<string, string[]> answers)
    {
        if (call.Name == DesktopSessionTools.AskUser)
        {
            return new ApprovalDecision(true, Message: answers["question"][0]);
        }

        var normalized = answers.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Length == 1 ? (object)entry.Value[0] : entry.Value);
        var payload = JsonSerializer.Serialize(new { answers = normalized });
        return new ApprovalDecision(true, payload);
    }

    private static IReadOnlyList<ApprovalQuestion> ReadQuestions(ToolCall call)
    {
        if (call.Name is not ("AskUserQuestion" or DesktopSessionTools.AskUser))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(call.ArgumentsJson);
            var input = document.RootElement;
            if (Property(input, "question") is { } prompt)
            {
                return [new ApprovalQuestion("question", prompt, [])];
            }

            if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("questions", out var questions) ||
                questions.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var result = new List<ApprovalQuestion>();
            foreach (var question in questions.EnumerateArray())
            {
                var text = Property(question, "question");
                if (text is null)
                {
                    continue;
                }

                var id = Property(question, "id") ?? text;
                var options = ReadOptions(question);
                var multiple = question.TryGetProperty("multiSelect", out var flag) && flag.ValueKind == JsonValueKind.True;
                result.Add(new ApprovalQuestion(id, text, options) { Multiple = multiple });
            }

            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<ApprovalOption> ReadOptions(JsonElement question)
    {
        if (!question.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var choices = new List<ApprovalOption>();
        foreach (var option in options.EnumerateArray())
        {
            if (Property(option, "label") is { Length: > 0 } label)
            {
                var description = Property(option, "description");
                var preview = Property(option, "preview");
                choices.Add(new ApprovalOption(label, description, preview));
            }
        }

        return choices;
    }

    private static string? Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;
}
