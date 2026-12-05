namespace Parley.Desktop.Infrastructure;

internal static class RegularPath
{
    internal static string Check(string path, bool directory)
    {
        var absolute = Path.GetFullPath(path);
        absolute = DesktopFileSystem.Instance.NormalizeSystemAliases(absolute);
        var expected = directory ? FileAttributes.Directory : 0;
        for (var current = absolute; current is not null; current = Path.GetDirectoryName(current))
        {
            var attributes = File.GetAttributes(current);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != expected)
            {
                throw new IOException("The path contains a link or an unexpected entry.");
            }

            expected = FileAttributes.Directory;
        }

        return absolute;
    }
}
