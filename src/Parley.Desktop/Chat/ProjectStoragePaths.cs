namespace Parley.Desktop.Chat;

internal static class ProjectStoragePaths
{
    internal static void Validate(string root, Guid? session)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException();
        }

        var project = new DirectoryInfo(root);
        for (var directory = project; directory is not null; directory = directory.Parent)
        {
            RequireRegular(directory.FullName, true);
        }

        var parley = Path.Combine(root, ".parley");
        RequireRegular(parley, true);
        var sessions = Path.Combine(parley, "sessions");
        RequireRegular(sessions, true);
        if (session is { } id)
        {
            var folder = Path.Combine(sessions, id.ToString("D"));
            RequireRegular(folder, true);
            RequireRegular(Path.Combine(folder, "meta.json"), false);
            RequireRegular(Path.Combine(folder, "messages.jsonl"), false);
        }
    }

    private static void RequireRegular(string path, bool isDirectory)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
                attributes.HasFlag(FileAttributes.Directory) != isDirectory)
            {
                throw new IOException("The project storage contains an invalid path.");
            }
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
    }
}
