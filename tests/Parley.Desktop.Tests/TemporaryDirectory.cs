using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    internal string Path { get; } = WorkspacePaths.Normalize(Directory.CreateTempSubdirectory("parley-desktop-").FullName);

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            };
            foreach (var file in Directory.EnumerateFiles(Path, "*", options))
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }

        Directory.Delete(Path, recursive: true);
    }
}
