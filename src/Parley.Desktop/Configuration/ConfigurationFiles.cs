using Parley.Core;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationFiles : IFileSystem, ISkillFiles
{
    public string GetFullPath(string path, string basePath) => Path.GetFullPath(path, basePath);

    public ValueTask<Stream> OpenAsync(FileOpenRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = RegularFileRead.Open(request.Path);
        return ValueTask.FromResult(stream);
    }

    public IReadOnlyList<string> ListDirectories(string root)
    {
        var directory = RegularPath.Check(root, directory: true);
        return Directory.GetDirectories(directory);
    }

    public ValueTask<Stream> OpenReadAsync(string file, CancellationToken cancellationToken)
    {
        var request = new FileOpenRequest(file, FileMode.Open, FileAccess.Read);
        return OpenAsync(request, cancellationToken);
    }
}
