using Parley.Core;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;
using Newtonsoft.Json.Linq;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationFiles(IReadOnlyList<string>? disabledServers = null) : IFileSystem, ISkillFiles
{
    public string GetFullPath(string path, string basePath) => Path.GetFullPath(path, basePath);

    public async ValueTask<Stream> OpenAsync(FileOpenRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Stream stream = RegularFileRead.Open(request.Path);
        if (disabledServers is not { Count: > 0 } || Path.GetFileName(request.Path) != "mcp.json")
        {
            return stream;
        }

        await using (stream)
        {
            using var input = new StreamReader(stream);
            var json = await input.ReadToEndAsync(cancellationToken);
            var configuration = JObject.Parse(json);
            if (configuration["mcpServers"] is JObject servers)
            {
                for (var index = 0; index < disabledServers.Count; index++)
                {
                    servers.Remove(disabledServers[index]);
                }
            }

            var bytes = System.Text.Encoding.UTF8.GetBytes(configuration.ToString(Newtonsoft.Json.Formatting.None));
            return new MemoryStream(bytes);
        }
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
