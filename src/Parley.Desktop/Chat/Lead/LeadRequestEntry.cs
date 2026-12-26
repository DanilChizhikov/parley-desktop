namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadRequestEntry(Guid Id, string Prompt)
{
    public bool Planning { get; init; } = true;
    public string? Error { get; init; }
}
