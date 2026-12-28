namespace Parley.Desktop.Chat.Lead;

internal enum LeadTaskStatus : byte
{
    None = 0,
    Queued = 1,
    Running = 2,
    Review = 3,
    Accepted = 4,
    Blocked = 5,
    Retired = 6,
}
