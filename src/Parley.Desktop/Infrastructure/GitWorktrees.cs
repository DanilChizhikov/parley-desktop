using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Infrastructure;

internal sealed class GitWorktrees(IProcessRunner processes, ISessionFileLocks locks)
{
    internal GitCommands Commands { get; } = new(processes);

    internal async Task<string?> ReadBaseAsync(string project, CancellationToken token)
    {
        string[] verify = ["rev-parse", "--verify", "HEAD^{commit}"];
        var head = await Commands.ReadAsync(project, verify, token);
        if (string.IsNullOrWhiteSpace(head))
        {
            return null;
        }

        string[] args = ["symbolic-ref", "--short", "HEAD"];
        var branch = await Commands.ReadAsync(project, args, token);
        return branch?.Trim() ?? head.Trim()[..7];
    }

    internal Task<string?> TryCreateAsync(string project, Guid id, CancellationToken token) =>
        TryCreateAsync(project, (id, null), token);

    internal async Task<string?> TryCreateAsync(string project, (Guid Id, WorktreeStart? Worktree) request, CancellationToken token)
    {
        var (id, start) = request;
        var root = await ReadPathAsync(project, ["rev-parse", "--show-toplevel"], token);
        var baseRef = start is null ? "HEAD" : "refs/heads/" + start.BaseBranch;
        var revision = await Commands.ReadAsync(project, ["rev-parse", "--verify", "--end-of-options", baseRef + "^{commit}"], token);
        if (root is null || string.IsNullOrWhiteSpace(revision))
        {
            return null;
        }

        var branch = start?.Branch ?? Branch(id);
        if (branch.StartsWith('-') ||
            await Commands.ReadAsync(project, ["check-ref-format", "refs/heads/" + branch], token) is null)
        {
            return null;
        }

        var folder = WorktreeFolder(project, id);
        var parent = Path.GetDirectoryName(folder)!;
        if (Directory.Exists(parent))
        {
            RegularPath.Check(parent, directory: true);
        }
        else
        {
            Directory.CreateDirectory(parent);
            RegularPath.Check(parent, directory: true);
        }

        string[] arguments = ["worktree", "add", "--no-track", "-b", branch, "--", folder, revision.Trim()];
        var cwd = Path.GetFullPath(Path.GetRelativePath(root, project), folder);
        var session = new SessionWorktree(id, cwd, branch);
        try
        {
            if (await Commands.ReadAsync(root, arguments, token) is null || !await VerifyAsync(project, session, token))
            {
                throw new AgentBackendException("worktree_create_failed", "Git could not create a verified session worktree.");
            }

            return cwd;
        }
        catch
        {
            await TryRollbackAsync(project, session);
            throw;
        }
    }

    internal async Task<bool> VerifyAsync(string project, SessionWorktree session, CancellationToken token)
    {
        var folder = WorktreeFolder(project, session.Id);
        try
        {
            RegularPath.Check(folder, directory: true);
            RegularPath.Check(session.Cwd, directory: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var root = await ReadPathAsync(project, ["rev-parse", "--show-toplevel"], token);
        if (root is null)
        {
            return false;
        }

        var expectedCwd = Path.GetFullPath(Path.GetRelativePath(root, project), folder);
        if (!WorkspacePaths.Equal(expectedCwd, session.Cwd))
        {
            return false;
        }

        var worktreeRoot = await ReadPathAsync(folder, ["rev-parse", "--show-toplevel"], token);
        var gitDirectory = await ReadPathAsync(root, ["rev-parse", "--path-format=absolute", "--git-common-dir"], token);
        var worktreeGit = await ReadPathAsync(folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], token);
        if (!WorkspacePaths.Equal(folder, worktreeRoot) || gitDirectory is null || !WorkspacePaths.Equal(gitDirectory, worktreeGit))
        {
            return false;
        }

        var list = await Commands.ReadAsync(root, ["worktree", "list", "--porcelain", "-z"], token);
        return list is not null && HasRegistration(list, folder, session.Branch ?? Branch(session.Id));
    }

    internal IDisposable Lock(string project, Guid id)
    {
        var folder = WorktreeFolder(project, id);
        var parent = Path.GetDirectoryName(folder)!;
        RegularPath.Check(parent, directory: true);
        var path = folder + ".lock";
        try
        {
            RegularPath.Check(path, directory: false);
        }
        catch (FileNotFoundException)
        {
        }

        return locks.TryAcquire(path)
            ?? throw new AgentBackendException("worktree_busy", "The session worktree is in use.");
    }

    internal async Task RemoveAsync(string project, SessionWorktree session, CancellationToken token)
    {
        if (!await VerifyAsync(project, session, token))
        {
            throw new AgentBackendException("worktree_unavailable", "The saved session worktree could not be verified.");
        }

        var folder = WorktreeFolder(project, session.Id);
        string[] inspect = ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignored=matching", "--ignore-submodules=none"];
        var status = await Commands.ReadAsync(folder, inspect, token);
        if (status is null || status.Length != 0)
        {
            throw new AgentBackendException("worktree_dirty", "The worktree must be clean before removal.");
        }

        string[] arguments = ["worktree", "remove", "--", folder];
        if (await Commands.ReadAsync(project, arguments, token) is null)
        {
            throw new AgentBackendException("worktree_remove_failed", "Git could not remove the worktree.");
        }
    }

    internal async Task TryRollbackAsync(string project, SessionWorktree session)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var gate = Lock(project, session.Id);
            if (await VerifyAsync(project, session, deadline.Token))
            {
                var branch = session.Branch ?? Branch(session.Id);
                var head = await Commands.ReadAsync(session.Cwd, ["rev-parse", "HEAD"], deadline.Token);
                await RemoveAsync(project, session, deadline.Token);
                if (!string.IsNullOrWhiteSpace(head))
                {
                    var reference = "refs/heads/" + branch;
                    await Commands.ReadAsync(project, ["update-ref", "-d", reference, head.Trim()], deadline.Token);
                }
            }
        }
        catch (Exception error) when (error is AgentBackendException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
        }
    }

    internal static string WorktreeFolder(string project, Guid id) =>
        Path.Combine(project, ".parley", "worktrees", id.ToString("D"));

    private async Task<string?> ReadPathAsync(string cwd, string[] arguments, CancellationToken token)
    {
        var line = await Commands.ReadAsync(cwd, arguments, token);
        return string.IsNullOrEmpty(line) ? null : WorkspacePaths.Normalize(line.TrimEnd('\r', '\n'));
    }

    internal static string Branch(Guid id) => $"parley/session-{id:D}";

    private static bool HasRegistration(string list, string folder, string branch)
    {
        var fields = list.Split('\0');
        var match = false;
        var sameBranch = false;
        var unavailable = false;
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            if (field.Length == 0)
            {
                if (match && sameBranch && !unavailable)
                {
                    return true;
                }

                match = sameBranch = unavailable = false;
            }
            else if (field.StartsWith("worktree ", StringComparison.Ordinal))
            {
                var registered = WorkspacePaths.Normalize(field["worktree ".Length..]);
                match = WorkspacePaths.Equal(folder, registered);
            }
            else if (field == "branch refs/heads/" + branch)
            {
                sameBranch = true;
            }
            else if (field == "locked" || field == "prunable" ||
                field.StartsWith("locked ", StringComparison.Ordinal) || field.StartsWith("prunable ", StringComparison.Ordinal))
            {
                unavailable = true;
            }
        }

        return false;
    }
}
