namespace Parley.Desktop.Files.Usages;

internal enum UsageIndexState : byte
{
    None = 0,
    Indexing = 1,
    Ready = 2,
    Unavailable = 3,
}
