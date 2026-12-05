using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    internal string Path { get; } = WorkspacePaths.Normalize(Directory.CreateTempSubdirectory("parley-desktop-").FullName);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
