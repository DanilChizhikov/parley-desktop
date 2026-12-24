using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Chat;

internal static class ChatImageCapture
{
    internal static bool IsScreenshotTool(string name)
    {
        var separator = name.LastIndexOf("__", StringComparison.Ordinal);
        var tool = separator >= 0 ? name[(separator + 2)..] : name;
        return tool.ToLowerInvariant() is "screenshot" or "take_screenshot" or "capture_screenshot" or "takescreenshot" or "capturescreenshot";
    }

    internal static bool IsImagePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp";
    }

    internal static async Task<AttachmentPreview?> ReadAsync(string path, string root, CancellationToken token)
    {
        try
        {
            var absolute = Path.GetFullPath(path, root);
            var bytes = await RegularFileRead.ReadAsync(absolute, AttachmentPreview.MaximumImageBytes, token);
            if (AttachmentPreview.Dimensions(bytes) is null)
            {
                return null;
            }

            return new AttachmentPreview(Path.GetFileName(absolute)) { ImageData = bytes, Origin = "Read" };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or OperationCanceledException)
        {
            return null;
        }
    }
}
