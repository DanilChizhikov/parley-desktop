namespace Parley.Desktop.Files;

internal enum FilePreviewState : byte
{
    None = 0,
    Text = 1,
    Binary = 2,
    TooLarge = 3,
}
