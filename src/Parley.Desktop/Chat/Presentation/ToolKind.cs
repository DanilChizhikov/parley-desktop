namespace Parley.Desktop.Chat.Presentation;

internal enum ToolKind : byte
{
    None = 0,
    Shell = 1,
    Read = 2,
    Write = 3,
    Edit = 4,
    MultiEdit = 5,
    Search = 6,
    WebFetch = 7,
    WebSearch = 8,
    Agent = 9,
    Todo = 10,
    Question = 11,
    PlanExit = 12,
    PlanEnter = 13,
    Skill = 14,
    Patch = 15,
    Image = 16,
    Delegate = 17,
    Mcp = 18,
    Other = 19,
}
