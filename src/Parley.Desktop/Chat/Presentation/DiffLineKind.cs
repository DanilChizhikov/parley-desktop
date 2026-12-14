namespace Parley.Desktop.Chat.Presentation;

internal enum DiffLineKind : byte
{
    None = 0,
    Context = 1,
    Added = 2,
    Removed = 3,
    Hunk = 4,
}
