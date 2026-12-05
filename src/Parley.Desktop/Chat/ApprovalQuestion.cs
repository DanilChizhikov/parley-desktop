namespace Parley.Desktop.Chat;

internal sealed record ApprovalQuestion(string Id, string Prompt, IReadOnlyList<string> Options)
{
    internal bool Multiple { get; init; }
}
