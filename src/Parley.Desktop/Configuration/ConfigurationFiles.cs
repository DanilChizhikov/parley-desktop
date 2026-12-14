using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationFiles : ISkillFiles
{
    public IReadOnlyList<string> ListDirectories(string root)
    {
        var directory = RegularPath.Check(root, directory: true);
        return Directory.GetDirectories(directory);
    }

    public ValueTask<Stream> OpenReadAsync(string file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stream = RegularFileRead.Open(file);
        return ValueTask.FromResult<Stream>(stream);
    }
}
