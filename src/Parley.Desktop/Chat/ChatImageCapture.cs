using Parley.Desktop.Infrastructure;
using Parley.Desktop.Files;
using Parley.Desktop.Workspace;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat;

internal static class ChatImageCapture
{
    internal static bool IsScreenshotTool(string name)
    {
        var separator = name.LastIndexOf("__", StringComparison.Ordinal);
        var tool = separator >= 0 ? name[(separator + 2)..] : name;
        return tool.ToLowerInvariant() is "screenshot" or "take_screenshot" or "capture_screenshot" or "takescreenshot" or "capturescreenshot";
    }

    internal static string? ImagePath(string name, string arguments, string? result)
    {
        var kind = ToolClassifier.Classify(name);
        var screenshot = IsScreenshotTool(name);
        if (kind is not (ToolKind.Read or ToolKind.Image) && !screenshot)
        {
            return null;
        }

        var input = ToolArguments.Parse(arguments);
        var path = input?.Text("file_path", "filePath", "path", "output_path", "outputPath", "filename");
        if (!IsImagePath(path) && screenshot)
        {
            var output = ToolArguments.Parse(result);
            path = output?.Text("file_path", "filePath", "path", "output_path", "outputPath", "filename");
        }

        return IsImagePath(path) ? path : null;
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
            var workspace = WorkspacePaths.Normalize(root);
            var absolute = WorkspacePaths.Normalize(Path.GetFullPath(path, workspace));
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var prefix = Path.EndsInDirectorySeparator(workspace) ? workspace : workspace + Path.DirectorySeparatorChar;
            if (!absolute.StartsWith(prefix, comparison) || !IsImagePath(absolute))
            {
                return null;
            }

            var relative = Path.GetRelativePath(workspace, absolute);
            var files = new ProjectFiles(workspace);
            var resolved = files.Resolve(relative, directory: false);
            var bytes = await RegularFileRead.ReadAsync(resolved, AttachmentPreview.MaximumImageBytes, token);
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
