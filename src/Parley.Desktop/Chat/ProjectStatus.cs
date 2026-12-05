namespace Parley.Desktop.Chat;

internal enum ProjectStatus : byte
{
    None = 0,
    Idle = 1,
    Running = 2,
    NeedsInput = 3,
    Stalled = 4,
    RateLimited = 5,
    Error = 6,
}
