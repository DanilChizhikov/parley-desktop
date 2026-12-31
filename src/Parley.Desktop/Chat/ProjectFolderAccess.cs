using System.Text;
using Parley.Core.Codex;
using Parley.Desktop.Files;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ProjectFolderAccess(WorkspaceProject project, WorkspaceStore store)
{
    private static readonly string[] InstructionFiles = ["AGENTS.md", "CLAUDE.md"];
    private static readonly System.Reflection.PropertyInfo? WritableRoots = typeof(CodexOptions).GetProperty("AdditionalWritableRoots");

    internal ProjectFiles Files { get; } = new(project.Root, project.Folders);
    internal IReadOnlyList<string> Paths { get; } = project.Folders.Select(folder => folder.Path).ToArray();

    internal static bool SupportsCodexEdits => WritableRoots is { CanWrite: true };

    internal void ConfigureCodex(CodexOptions options) => WritableRoots?.SetValue(options, Paths);

    internal async Task VerifyAsync(CancellationToken token)
    {
        var state = await store.ReadAsync(token);
        var current = state.Find(project.Root);
        if (current is null || !current.Folders.SequenceEqual(project.Folders))
            throw new IOException("The shared folders changed. Reopen this chat.");
        for (var i = 0; i < Paths.Count; i++)
        {
            var path = Paths[i];
            if (!Path.IsPathFullyQualified(path) || path == Path.GetPathRoot(path))
                throw new IOException("Invalid project folder.");
            RegularPath.Check(path, true);
        }
    }

    internal async Task<string> InstructionsAsync(CancellationToken token)
    {
        var context = new StringBuilder("Shared project. Work only in the listed folders. Use alias/path in references and project tools. Apply each folder's instructions only within it.\n");
        for (var i = 0; i < project.Folders.Count; i++)
        {
            var folder = project.Folders[i];
            context.AppendLine($"{folder.Alias} = {folder.Path}");
        }
        for (var i = 0; i < project.Folders.Count; i++)
        {
            var folder = project.Folders[i];
            for (var j = 0; j < InstructionFiles.Length; j++)
            {
                var file = InstructionFiles[j];
                var path = Path.Combine(folder.Path, file);
                if (!File.Exists(path))
                    continue;
                var bytes = await RegularFileRead.ReadAsync(path, 65536, token);
                if (bytes is null)
                    throw new IOException($"Instruction file exceeds 64 KiB: {path}");
                var text = Encoding.UTF8.GetString(bytes);
                context.AppendLine($"\n{folder.Alias}/{file}\n{text}");
            }
        }
        return context.ToString();
    }
}
