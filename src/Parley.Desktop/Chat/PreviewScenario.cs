namespace Parley.Desktop.Chat;

internal enum PreviewScenario : byte
{
    None = 0,
    Showcase = 1,
    Markdown = 2,
    Reasoning = 3,
    Tools = 4,
    Edits = 5,
    Permission = 6,
    Question = 7,
    Plan = 8,
    Todos = 9,
    Notices = 10,
    SignIn = 11,
    Failure = 12,
    LongTurn = 13,
    ContextFull = 14,
    Delegation = 15,
    Subagents = 16,
    ToolGallery = 17,
}
