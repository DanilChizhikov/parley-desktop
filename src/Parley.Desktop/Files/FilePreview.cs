namespace Parley.Desktop.Files;

internal sealed record FilePreview(FilePreviewState State, string? Text = null)
{
    internal FileFormat? Format { get; init; }
    internal FileRevision Revision { get; init; }
}
