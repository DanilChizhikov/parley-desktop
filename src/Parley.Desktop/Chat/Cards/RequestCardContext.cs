using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Cards;

internal sealed record RequestCardContext(string Root, bool AllowBypass)
{
    internal bool AllowAcceptEdits { get; init; } = true;
    internal Func<ToolAllowRule, Task>? AlwaysAllow { get; init; }
    internal Func<Task<bool>>? ConfirmBypass { get; init; }
    internal Action<ChatFileLink>? OpenFile { get; init; }
}
