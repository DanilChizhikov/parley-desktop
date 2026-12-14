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

        var questions = ToolQuestion.Parse(call.ArgumentsJson);
        var result = new ApprovalQuestion[questions.Count];
        for (var index = 0; index < questions.Count; index++)
        {
            var question = questions[index];
            result[index] = new ApprovalQuestion(question.Id, question.Prompt, question.Choices) { Multiple = question.Multiple };
        }

        return result;
    }
}
