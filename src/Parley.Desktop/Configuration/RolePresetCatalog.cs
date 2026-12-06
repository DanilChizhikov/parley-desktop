using System.Text;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;
using YamlDotNet.Core;

namespace Parley.Desktop.Configuration;

internal sealed class RolePresetCatalog
{
    private static readonly RolePreset[] BuiltIns =
    [
        new("orchestrator", "", "Coordinate the work through permitted child chats. Review the returned results before continuing.")
        {
            BuiltIn = true, HandoffMode = RoleHandoffMode.AskApproval, AllowedTargets = ["worker", "reviewer"]
        },
        new("worker", "", "Complete the assigned task within its scope. Explain the outcome and verification.") { BuiltIn = true },
        new("reviewer", "", "Review the work and report concrete findings with file references.") { BuiltIn = true }
    ];

    private readonly Dictionary<string, RolePreset> _roles = BuiltIns.ToDictionary(role => role.Name, StringComparer.Ordinal);
    private readonly List<string> _invalid = [];
    private readonly List<string> _overrides = [];

    internal IReadOnlyDictionary<string, RolePreset> Roles => _roles;
    internal IReadOnlyList<string> Invalid => _invalid;
    internal IReadOnlyList<string> Overrides => _overrides;

    internal static RolePreset? BuiltIn(string? name) =>
        BuiltIns.FirstOrDefault(role => role.Name == name);

    internal static async Task<RolePresetCatalog> ReadAsync(string library, string? directory, CancellationToken token)
    {
        var catalog = new RolePresetCatalog();
        if (Directory.Exists(library))
        {
            await catalog.ReadFolderAsync(library, libraryOnly: true, token);
        }

        if (!string.IsNullOrWhiteSpace(directory))
        {
            await catalog.ReadFolderAsync(directory, libraryOnly: false, token);
        }

        return catalog;
    }

    private async Task ReadFolderAsync(string root, bool libraryOnly, CancellationToken token)
    {
        try
        {
            var folder = RegularPath.Check(root, directory: true);
            var directories = Directory.GetDirectories(folder);
            Array.Sort(directories, StringComparer.Ordinal);
            if (!libraryOnly)
            {
                var files = Directory.GetFiles(folder, "*.md");
                Array.Sort(files, StringComparer.Ordinal);
                for (var index = 0; index < files.Length; index++)
                {
                    await ReadFileAsync(files[index], token);
                }
            }

            for (var index = 0; index < directories.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var child = directories[index];
                if (Path.GetFileName(child).StartsWith('.') || File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                if (libraryOnly)
                {
                    var skill = Path.Combine(child, "SKILL.md");
                    if (File.Exists(skill))
                    {
                        await ReadFileAsync(skill, token);
                    }
                }
                else
                {
                    await ReadFolderAsync(child, libraryOnly: false, token);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _invalid.Add(root);
        }
    }

    private async Task ReadFileAsync(string path, CancellationToken token)
    {
        try
        {
            var bytes = await RegularFileRead.ReadAsync(path, 150_000, token) ?? throw new IOException();
            var text = Encoding.UTF8.GetString(bytes);
            var folder = Path.GetDirectoryName(path)!;
            var role = RolePresetMarkdown.Read(text, folder);
            if (role is not null)
            {
                if (_roles.ContainsKey(role.Name))
                {
                    _overrides.Add(path);
                }

                _roles[role.Name] = role;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or YamlException or FormatException)
        {
            _invalid.Add(path);
        }
    }
}
