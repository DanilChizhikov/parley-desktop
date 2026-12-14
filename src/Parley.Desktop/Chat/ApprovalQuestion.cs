namespace Parley.Desktop.Chat;

internal sealed record ApprovalQuestion(string Id, string Prompt, IReadOnlyList<Core.QuestionChoice> Choices)
{
    internal IEnumerable<string> Options => Choices.Select(choice => choice.Label);
    internal bool Multiple { get; init; }
}
