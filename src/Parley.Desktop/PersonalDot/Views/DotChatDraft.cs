namespace Parley.Desktop.PersonalDot.Views;

internal sealed record DotChatDraft
{
    internal string Text { get; init; } = "";
    internal string? ExpectedSettingsIdentity { get; init; }
    internal DotContextSelection Context { get; init; } = DotContextSelection.Empty;
}
