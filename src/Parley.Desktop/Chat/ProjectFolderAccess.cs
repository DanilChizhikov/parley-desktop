using System.Text;
using Parley.Core;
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

    internal static bool AllowsAcceptEdits(BackendKind kind, bool multiFolder) =>
        kind != BackendKind.Codex || !multiFolder || SupportsCodexEdits;

    internal static PermissionMode NormalizeMode(BackendKind kind, bool multiFolder, PermissionMode mode) =>
        mode == PermissionMode.AcceptEdits && !AllowsAcceptEdits(kind, multiFolder) ? PermissionMode.Manual : mode;

    internal void ConfigureCodex(CodexOptions options) => WritableRoots?.SetValue(options, Paths);

    internal async Task VerifyAsync(CancellationToken token)
    {
        using var lease = await AcquireUseAsync(token);
    }

    internal async Task<IDisposable> AcquireUseAsync(CancellationToken token)
    {
        var lease = await store.AcquireFolderUseAsync(project, token);
        try
        {
            for (var i = 0; i < Paths.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var path = Paths[i];
                if (!Path.IsPathFullyQualified(path) || path == Path.GetPathRoot(path))
                    throw new IOException("Invalid project folder.");
                RegularPath.Check(path, true);
            }
            token.ThrowIfCancellationRequested();
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal async Task<IDisposable> AcquireWithAsync(Func<CancellationToken, Task<IDisposable>> acquire, CancellationToken token)
    {
        var membership = await AcquireUseAsync(token);
        try { return new CombinedLease(membership, await acquire(token)); }
        catch { membership.Dispose(); throw; }
    }

    private sealed class CombinedLease(IDisposable membership, IDisposable operation) : IDisposable
    {
        private IDisposable? _operation = operation;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _operation, null) is not { } held) return;
            try { held.Dispose(); }
            finally { membership.Dispose(); }
        }
    }

    internal async Task<string> InstructionsAsync(CancellationToken token)
    {
        using var lease = await AcquireUseAsync(token);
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
