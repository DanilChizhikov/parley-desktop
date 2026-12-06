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
        if (!NamePattern().IsMatch(name) || markdown.Length is 0 or > 150_000)
        {
            throw new ArgumentException("Invalid skill.");
        }

        var path = Path.Combine(root, "skills", name, "SKILL.md");
        Save(path, markdown);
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
