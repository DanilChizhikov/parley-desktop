namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed record UnityCliFileStamp(
    long Length, long Modified, long ModifiedFraction, long Changed, long ChangedFraction,
    ulong Device, ulong FileIdLow, ulong FileIdHigh);
