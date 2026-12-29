using Avalonia.Platform.Storage;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotContextFiles
{
    internal const int MaximumFileBytes = 1024 * 1024;
    internal const int MaximumCombinedBytes = 4 * 1024 * 1024;

    internal static bool IsInside(string project, string candidate)
    {
        var root = DesktopFileSystem.Instance.NormalizeSystemAliases(Path.GetFullPath(project));
        var target = DesktopFileSystem.Instance.NormalizeSystemAliases(Path.GetFullPath(candidate));
        var relative = Path.GetRelativePath(root, target);
        if (relative == "." || Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            return false;
        try
        {
            RegularPath.Check(root, directory: true);
            RegularPath.Check(target, directory: false);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static DotBoundContextFile Open(string project, string path)
    {
        if (!IsInside(project, path))
            throw new IOException("Choose a real file inside the selected project.");
        return new DotBoundContextFile(path);
    }

    internal static async Task<DotAttachment> ReadAsync(IStorageFile file, string project, CancellationToken token)
    {
        var path = file.TryGetLocalPath() ?? throw new IOException("Choose a local project file.");
        using var input = Open(project, path);
        var bytes = await input.ReadAsync(token);
        return new DotAttachment { Name = Path.GetFileName(path), Bytes = bytes };
    }
}
