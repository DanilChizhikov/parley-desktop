using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal sealed class McpConfigurationSnapshot
{
    private const int MaxFileBytes = 16 * 1024 * 1024;

    private readonly string _root;
    private readonly string _globalPath;
    private readonly string _projectPath;
    private readonly byte[]? _global;
    private readonly byte[]? _project;

    internal string Revision { get; }

    private McpConfigurationSnapshot(string root, (string Path, byte[]? Content) global, (string Path, byte[]? Content) project)
    {
        _root = root;
        _globalPath = global.Path;
        _projectPath = project.Path;
        _global = global.Content;
        _project = project.Content;
        Revision = RevisionOf(_global) + ":" + RevisionOf(_project);
    }

    internal static async Task<McpConfigurationSnapshot> CaptureAsync(string root, string global, CancellationToken token)
    {
        var globalPath = Path.GetFullPath(Path.Combine(global, "mcp.json"));
        var projectPath = Path.GetFullPath(Path.Combine(root, ".parley", "mcp.json"));
        var shared = await ReadOptionalAsync(globalPath, token);
        var local = globalPath == projectPath ? shared : await ReadOptionalAsync(projectPath, token);
        return new McpConfigurationSnapshot(root, (globalPath, shared), (projectPath, local));
    }

    internal Task<McpConfiguration> LoadAsync(IReadOnlyList<string> disabled, CancellationToken token)
    {
        var files = new SnapshotFiles(this, disabled);
        var paths = new McpConfigurationPaths(_root, _root) { GlobalConfiguration = _globalPath };
        return McpConfiguration.LoadAsync(files, paths, token);
    }

    private static string RevisionOf(byte[]? content) =>
        content is null ? string.Empty : Convert.ToHexString(SHA256.HashData(content));

    private static async Task<byte[]?> ReadOptionalAsync(string path, CancellationToken token)
    {
        try
        {
            return await RegularFileRead.ReadAsync(path, MaxFileBytes, token) ?? throw new IOException("MCP configuration exceeds the allowed size.");
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private sealed class SnapshotFiles(McpConfigurationSnapshot snapshot, IReadOnlyList<string> disabled) : IFileSystem
    {
        public string GetFullPath(string path, string basePath) => Path.GetFullPath(path, basePath);

        public ValueTask<Stream> OpenAsync(FileOpenRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = request.Path == snapshot._globalPath ? snapshot._global :
                request.Path == snapshot._projectPath ? snapshot._project : null;
            if (content is null)
            {
                throw new FileNotFoundException("MCP configuration is unavailable.", request.Path);
            }

            if (disabled.Count > 0)
            {
                content = ExcludeServers(content);
            }

            var stream = new MemoryStream(content, writable: false);
            return ValueTask.FromResult<Stream>(stream);
        }

        private byte[] ExcludeServers(byte[] content)
        {
            using var stream = new MemoryStream(content, writable: false);
            using var reader = new StreamReader(stream);
            var document = JObject.Parse(reader.ReadToEnd());
            if (document["mcpServers"] is JObject servers)
            {
                for (var index = 0; index < disabled.Count; index++)
                {
                    servers.Remove(disabled[index]);
                }
            }

            var filtered = document.ToString(Newtonsoft.Json.Formatting.None);
            return Encoding.UTF8.GetBytes(filtered);
        }
    }
}
