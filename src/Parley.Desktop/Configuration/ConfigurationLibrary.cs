using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Configuration;

internal sealed partial class ConfigurationLibrary(string root, ISessionFileLocks locks)
{
    internal async Task<string> ReadServersAsync(CancellationToken token)
    {
        var path = Path.Combine(root, "mcp.json");
        try
        {
            var bytes = await RegularFileRead.ReadAsync(path, 1024 * 1024, token) ?? throw new IOException();
            return Encoding.UTF8.GetString(bytes);
        }
        catch (FileNotFoundException)
        {
            return "{\n  \"mcpServers\": {}\n}";
        }
        catch (DirectoryNotFoundException)
        {
            return "{\n  \"mcpServers\": {}\n}";
        }
    }

    internal void SaveServers(string text)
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
        Save(path, text);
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

    internal string[] SkillNames()
    {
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
        var path = SkillPath(name);
        var bytes = await RegularFileRead.ReadAsync(path, 150_000, token) ?? throw new IOException("The skill is too large.");
        return Encoding.UTF8.GetString(bytes);
    }

    internal void DeleteSkill(string name)
    {
        var path = SkillPath(name);
        var regular = RegularPath.Check(path, directory: false);
        using var gate = locks.TryAcquire(path + ".lock") ?? throw new IOException("The skill is in use.");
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

    private void Save(string path, string text)
    {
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

        var content = Encoding.UTF8.GetBytes(text);
        DesktopFileSystem.Instance.ReplaceFileAtomically(path, content);
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("authorization|password|secret|token|api[-_]?key|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialNamePattern();
}
