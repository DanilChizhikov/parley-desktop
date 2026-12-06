namespace Parley.Desktop.Chat.Presentation;

internal readonly record struct DiffLine(DiffLineKind Kind, string Text, int OldNumber, int NewNumber);
