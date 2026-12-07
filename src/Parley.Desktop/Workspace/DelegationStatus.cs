namespace Parley.Desktop.Workspace;

internal enum DelegationStatus : byte
{
    None = 0,
    Queued = 1,
    Running = 2,
    AwaitingReview = 3,
    Ready = 4,
    Delivered = 5,
    Withheld = 6,
    Failed = 7,
    Cancelled = 8,
    Interrupted = 9,
}
