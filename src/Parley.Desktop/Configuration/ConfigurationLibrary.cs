using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Configuration;

internal sealed partial class ConfigurationLibrary(string root, ISessionFileLocks locks)
{
    private const string EmptyServers = "{\n  \"mcpServers\": {}\n}";

    internal async Task<string> ReadServersAsync(CancellationToken token)
    {
        WorkspacePaths.RequireTestProfile();
        var path = Path.Combine(root, "mcp.json");
        try
        {
            var bytes = await RegularFileRead.ReadAsync(path, 1024 * 1024, token) ?? throw new IOException();
            return Encoding.UTF8.GetString(bytes);
        }
        catch (FileNotFoundException)
        {
            return EmptyServers;
        }
        catch (DirectoryNotFoundException)
        {
            return EmptyServers;
        }
    }

    internal void SaveServers(string text, string? expected = null)
    {
        if (text.Length > 256_000 || JObject.Parse(text)["mcpServers"] is not JObject servers)
        {
            throw new ArgumentException("Invalid MCP configuration.");
        }

        foreach (var server in servers)
        {
            if (!NamePattern().IsMatch(server.Key) || server.Value is not JObject definition ||
                (string?)definition["transport"] is not ("stdio" or "http"))
            {
                throw new ArgumentException("Invalid MCP server.");
            }

            var values = definition["env"] as JObject ?? definition["headers"] as JObject;
            if (values is null)
            {
                continue;
            }

            foreach (var field in values)
            {
                if (CredentialNamePattern().IsMatch(field.Key) && field.Value is not JObject { Count: 1 })
                {
                    throw new ArgumentException("Use a keychain reference for credentials.");
                }

                if (field.Value is JObject reference && (reference.Count != 1 ||
                    reference["secretRef"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)reference["secretRef"])))
                {
                    throw new ArgumentException("Invalid keychain reference.");
                }
            }
        }

        var path = Path.Combine(root, "mcp.json");
        Save(path, text, expected);
    }

    internal void SaveSkill(string name, string markdown)
    {
        if (markdown.Length is 0 or > 150_000)
        {
            throw new ArgumentException("Invalid skill.");
        }

        var path = SkillPath(name);
        Save(path, markdown);
    }

    internal async Task<string> ImportSkillAsync(string source, CancellationToken token)
    {
        WorkspacePaths.RequireTestProfile();
        var folder = RegularPath.Check(source, directory: true);
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        var skillFile = SkillPath(name);
        var library = RegularPath.Check(Directory.CreateDirectory(root).FullName, directory: true);
        var relative = Path.GetRelativePath(folder, library);
        if (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException("Select a skill folder outside the library's parent folders.");
        }

        var sourceSkill = Path.Combine(folder, "SKILL.md");
        if (await RegularFileRead.ReadAsync(sourceSkill, 150_000, token) is not { Length: > 0 })
        {
            throw new IOException("The skill file is empty or too large.");
        }

        var destination = Path.GetDirectoryName(skillFile)!;
        var parent = Path.GetDirectoryName(destination)!;
        RegularPath.Check(Directory.CreateDirectory(parent).FullName, directory: true);
        var staging = Path.Combine(library, ".skill-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            await CopySkillFolderAsync(folder, staging, token);
            token.ThrowIfCancellationRequested();
            WorkspacePaths.RequireTestProfile();
            Directory.Move(staging, destination);
            return name;
        }
        finally
        {
            WorkspacePaths.RequireTestProfile();
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    internal string[] SkillNames()
    {
        WorkspacePaths.RequireTestProfile();
        var folder = Path.Combine(root, "skills");
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var regular = RegularPath.Check(folder, directory: true);
        return Directory.EnumerateDirectories(regular)
            .Where(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 && File.Exists(Path.Combine(path, "SKILL.md")))
            .Select(Path.GetFileName).OfType<string>().Where(name => NamePattern().IsMatch(name)).Order(StringComparer.Ordinal).ToArray();
    }

    internal async Task<string> ReadSkillAsync(string name, CancellationToken token)
    {
        WorkspacePaths.RequireTestProfile();
        var path = SkillPath(name);
        var bytes = await RegularFileRead.ReadAsync(path, 150_000, token) ?? throw new IOException("The skill is too large.");
        return Encoding.UTF8.GetString(bytes);
    }

    internal void DeleteSkill(string name)
    {
        WorkspacePaths.RequireTestProfile();
        var path = SkillPath(name);
        var regular = RegularPath.Check(path, directory: false);
        using var gate = locks.TryAcquire(path + ".lock") ?? throw new IOException("The skill is in use.");
        WorkspacePaths.RequireTestProfile();
        File.Delete(regular);
    }

    private string SkillPath(string name)
    {
        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException("Invalid skill name.");
        }

        return Path.Combine(root, "skills", name, "SKILL.md");
    }

    private static async Task CopySkillFolderAsync(string source, string target, CancellationToken token)
    {
        var folder = RegularPath.Check(source, directory: true);
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            token.ThrowIfCancellationRequested();
            var attributes = File.GetAttributes(path);
            var destination = Path.Combine(target, Path.GetFileName(path));
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("A skill folder cannot contain symbolic links.");
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.CreateDirectory(destination);
                await CopySkillFolderAsync(path, destination, token);
            }
            else
            {
                await using var input = RegularFileRead.Open(path);
                await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 8192, useAsync: true);
                await input.CopyToAsync(output, token);
            }
        }
    }

    private void Save(string path, string text, string? expected = null)
    {
        WorkspacePaths.RequireTestProfile();
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        RegularPath.Check(folder, directory: true);
        using var gate = locks.TryAcquire(path + ".lock") ?? throw new IOException("The configuration is in use.");
        try
        {
            RegularPath.Check(path, directory: false);
        }
        catch (FileNotFoundException)
        {
        }

        if (expected is not null && !MatchesSnapshot(path, expected))
        {
            throw new McpSnapshotChangedException();
        }

        var content = Encoding.UTF8.GetBytes(text);
        WorkspacePaths.RequireTestProfile();
        DesktopFileSystem.Instance.ReplaceFileAtomically(path, content);
    }

    private static bool MatchesSnapshot(string path, string expected)
    {
        try
        {
            using var stream = RegularFileRead.Open(path);
            var bytes = Encoding.UTF8.GetBytes(expected);
            if (stream.Length != bytes.Length)
            {
                return false;
            }

            var current = new byte[bytes.Length];
            stream.ReadExactly(current);
            return current.AsSpan().SequenceEqual(bytes);
        }
        catch (FileNotFoundException)
        {
            return expected == EmptyServers;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("authorization|password|secret|token|api[-_]?key|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialNamePattern();
}
