using System.Security.Cryptography;
using System.Text;

namespace Parley.Desktop.Configuration;

/// <summary>A Claude Code skill in the project's <c>.claude/skills/&lt;folder&gt;/SKILL.md</c>.</summary>
internal sealed record ClaudeProjectSkill(string Name, string Description, string Folder);

/// <summary>
/// Finds the project's Claude Code skills and hands the enabled ones to the CLI as a generated plugin.
/// Parley starts Claude with <c>--setting-sources ""</c> so a repository cannot change Parley's settings
/// (hooks, permissions, apiKeyHelper). That also hides <c>.claude/skills</c>, so the chosen skills are linked into a
/// plugin directory passed with <c>--plugin-dir</c>; the CLI then runs them natively, including <c>/name args</c>.
/// </summary>
internal static class ClaudeProjectSkills
{
    internal const string PluginName = "project";
    private const int MaximumBytes = 256 * 1024;

    internal static IReadOnlyList<ClaudeProjectSkill> Load(string root)
    {
        var directory = SkillsDirectory(root);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var skills = new List<ClaudeProjectSkill>();
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(directory))
            {
                var file = Path.Combine(folder, "SKILL.md");
                if (Read(file) is not { } text)
                {
                    continue;
                }

                var name = Path.GetFileName(folder);
                var (declared, description) = Frontmatter(text);
                var skill = new ClaudeProjectSkill(string.IsNullOrWhiteSpace(declared) ? name : declared.Trim(), description ?? string.Empty, name);
                if (skills.All(existing => existing.Name != skill.Name))
                {
                    skills.Add(skill);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return skills.OrderBy(skill => skill.Name, StringComparer.Ordinal).ToArray();
    }

    internal static string SkillsDirectory(string root) => Path.Combine(root, ".claude", "skills");

    /// <summary>
    /// Builds the plugin for the enabled skills and returns its directory, or null when no skill is enabled.
    /// Skills are linked from the working directory (a worktree has its own copy) when it has them, else from the root.
    /// The directory name holds a hash of the selection, so a different selection gives different launch arguments.
    /// </summary>
    internal static string? PreparePlugin(string pluginsRoot, Guid session, (string Root, string WorkingDirectory) project,
        IReadOnlyList<ClaudeProjectSkill> enabled)
    {
        if (enabled.Count == 0)
        {
            return null;
        }

        var sources = enabled.Select(skill => (skill.Folder, Source: Source(project, skill.Folder))).ToArray();
        var key = string.Join('\n', sources.Select(item => item.Folder + "\0" + item.Source));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        var sessionRoot = Path.Combine(pluginsRoot, session.ToString("N"));
        var plugin = Path.Combine(sessionRoot, hash);
        if (!File.Exists(Path.Combine(plugin, ".claude-plugin", "plugin.json")))
        {
            var staging = plugin + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            Directory.CreateDirectory(Path.Combine(staging, ".claude-plugin"));
            Directory.CreateDirectory(Path.Combine(staging, "skills"));
            File.WriteAllText(Path.Combine(staging, ".claude-plugin", "plugin.json"),
                $$"""{"name":"{{PluginName}}","description":"Claude Code skills of the project, chosen in Parley.","version":"1.0.0"}""");
            foreach (var (folder, source) in sources)
            {
                Link(Path.Combine(staging, "skills", folder), source);
            }

            try
            {
                Directory.Move(staging, plugin);
            }
            catch (IOException) when (Directory.Exists(plugin))
            {
                DeletePlugin(staging);
            }
        }

        RemoveOthers(sessionRoot, plugin);
        return plugin;
    }

    private static string Source((string Root, string WorkingDirectory) project, string folder)
    {
        var local = Path.Combine(SkillsDirectory(project.WorkingDirectory), folder);
        return Directory.Exists(local) ? local : Path.Combine(SkillsDirectory(project.Root), folder);
    }

    private static void Link(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Copy(target, path);
        }
    }

    private static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            Copy(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    private static void RemoveOthers(string sessionRoot, string keep)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(sessionRoot))
            {
                if (!string.Equals(directory, keep, StringComparison.Ordinal))
                {
                    DeletePlugin(directory);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Removes the skill links first, so deleting the plugin can never reach the project's skill files.</summary>
    internal static void DeletePlugin(string plugin)
    {
        var skills = Path.Combine(plugin, "skills");
        if (Directory.Exists(skills))
        {
            foreach (var entry in new DirectoryInfo(skills).EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget is not null)
                {
                    entry.Delete();
                }
            }
        }

        Directory.Delete(plugin, true);
    }

    private static string? Read(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaximumBytes)
            {
                return null;
            }

            return File.ReadAllText(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads <c>name</c> and <c>description</c> from the YAML frontmatter, including folded and quoted values.</summary>
    internal static (string? Name, string? Description) Frontmatter(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != "---")
        {
            return (null, null);
        }

        string? name = null;
        string? description = null;
        for (var index = 1; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Trim() == "---")
            {
                break;
            }

            var colon = line.IndexOf(':');
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (value is ">" or "|" or ">-" or "|-" or "")
            {
                var block = new List<string>();
                while (index + 1 < lines.Length && lines[index + 1].Length > 0 && char.IsWhiteSpace(lines[index + 1][0]))
                {
                    block.Add(lines[++index].Trim());
                }

                value = string.Join(' ', block);
            }

            value = Unquote(value);
            if (key == "name")
            {
                name = value;
            }
            else if (key == "description")
            {
                description = value;
            }
        }

        return (name, description);
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'') ? value[1..^1] : value;
}
