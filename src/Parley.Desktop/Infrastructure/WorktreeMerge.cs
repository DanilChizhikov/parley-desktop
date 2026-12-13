using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Infrastructure;

internal sealed class WorktreeMerge(GitCommands git, GitWorktrees worktrees, ISessionFileLocks locks)
{
    internal async Task<WorktreeReview> ReviewAsync(string project, SessionWorktree session, CancellationToken token)
    {
        using var gate = worktrees.Lock(project, session.Id);
        return await InspectAsync(project, (session, true), token);
    }

    internal Task<WorktreeReview> SnapshotAsync(string project, SessionWorktree session, CancellationToken token) =>
        InspectAsync(project, (session, true), token);

    internal Task<WorktreeReview> CaptureAsync(string project, SessionWorktree session, CancellationToken token) =>
        InspectAsync(project, (session, false), token);

    internal async Task<string?> PatchAsync(WorktreeReview review, WorktreeChange change, CancellationToken token)
    {
        var path = ":(literal)" + change.Path;
        string[] args = ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames",
            review.Comparison, review.Tree, "--", path];
        return await git.ReadAsync(review.MainRoot, args, token);
    }

    internal async Task<bool> ApplyAsync(string project,
        (SessionWorktree Session, WorktreeReview Review, Func<bool> CanApply) request, CancellationToken token)
    {
        using var sessionGate = worktrees.Lock(project, request.Session.Id);
        var main = request.Review.MainRoot;
        var common = await RequiredAsync(main, ["rev-parse", "--path-format=absolute", "--git-common-dir"], token);
        var lockPath = Path.Combine(common, "parley-merge.lock");
        if (File.Exists(lockPath))
        {
            RegularPath.Check(lockPath, directory: false);
        }

        using var mergeGate = locks.TryAcquire(lockPath) ?? throw Error("worktree_busy");
        var current = await InspectAsync(project, (request.Session, false), token);
        if (!SameSnapshot(current, request.Review))
        {
            throw Error("worktree_review_stale");
        }

        await CheckMainAsync(current, token);
        var sessionRoot = GitWorktrees.WorktreeFolder(project, request.Session.Id);
        await CheckOperationAsync(sessionRoot, token);
        var committedTree = await RequiredAsync(sessionRoot, ["rev-parse", "HEAD^{tree}"], token);
        var snapshot = current.Tree != committedTree;
        var source = snapshot
            ? await RequiredAsync(sessionRoot, ["commit-tree", current.Tree, "-p", current.SessionHead,
                "-m", "saved session changes"], token)
            : current.SessionHead;
        if (await IsAncestorAsync(main, (source, current.MainHead), token))
        {
            return false;
        }

        var candidate = source;
        if (!await IsAncestorAsync(main, (current.MainHead, source), token))
        {
            var merge = await git.RunAsync(main, (["merge-tree", "--write-tree", "--no-messages", current.MainHead, source], null), token);
            if (merge is { ExitCode: 1 })
            {
                throw Error("worktree_merge_conflict");
            }

            var tree = merge is { ExitCode: 0, Output: { } output } ? output.Trim() : null;
            if (string.IsNullOrEmpty(tree))
            {
                throw Error("worktree_merge_failed");
            }

            candidate = await RequiredAsync(main, ["commit-tree", tree, "-p", current.MainHead, "-p", source,
                "-m", "merged session changes"], token);
        }

        var confirmed = await InspectAsync(project, (request.Session, false), token);
        if (!SameSnapshot(current, confirmed) || !request.CanApply())
        {
            throw Error("worktree_review_stale");
        }

        await CheckOperationAsync(sessionRoot, token);
        if (snapshot)
        {
            await RunCheckedAsync(sessionRoot, ["reset", "--mixed", "--no-refresh", source], token);
        }

        await CheckMainAsync(current, token);
        if (!request.CanApply())
        {
            throw Error("worktree_review_stale");
        }

        await RunCheckedAsync(main, ["merge", "--ff-only", "--no-autostash", "--no-overwrite-ignore", "--", candidate], token);
        return true;
    }

    private async Task<WorktreeReview> InspectAsync(string project,
        (SessionWorktree Session, bool IncludeChanges) request, CancellationToken token)
    {
        var session = request.Session;
        if (!await worktrees.VerifyAsync(project, session, token))
        {
            throw Error("worktree_unavailable");
        }

        var rootPath = await RequiredAsync(project, ["rev-parse", "--show-toplevel"], token);
        var main = WorkspacePaths.Normalize(rootPath);
        var sessionRoot = GitWorktrees.WorktreeFolder(project, session.Id);
        var target = await CurrentBranchAsync(main, token);
        var mainHead = await RequiredAsync(main, ["rev-parse", "HEAD"], token);
        var sessionHead = await RequiredAsync(sessionRoot, ["rev-parse", "HEAD"], token);
        var tree = await CaptureTreeAsync((sessionRoot, session.Cwd, sessionHead), token);
        var comparison = request.IncludeChanges ? await RequiredAsync(main, ["merge-base", mainHead, sessionHead], token) : string.Empty;
        var changes = request.IncludeChanges ? await ListChangesAsync(main, (comparison, tree), token) : [];
        return new WorktreeReview
        {
            MainRoot = main, Target = target, MainHead = mainHead, SessionHead = sessionHead,
            Tree = tree, Comparison = comparison, Changes = changes
        };
    }

    private async Task<string> CaptureTreeAsync((string Root, string Project, string Head) source, CancellationToken token)
    {
        var temporary = Directory.CreateTempSubdirectory("parley-index-");
        var index = Path.Combine(temporary.FullName, "index");
        try
        {
            var project = Path.GetRelativePath(source.Root, source.Project);
            var metadata = Path.Combine(project, ".parley").Replace(Path.DirectorySeparatorChar, '/');
            var exclude = ":(exclude,literal)" + (project == "." ? ".parley" : metadata);
            await RunIndexAsync(source.Root, (["read-tree", source.Head], index), token);
            await RunIndexAsync(source.Root, (["add", "-A", "--", ".", exclude], index), token);
            var result = await RunIndexAsync(source.Root, (["write-tree"], index), token);
            return result.Trim();
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private async Task<WorktreeChange[]> ListChangesAsync(string main, (string Base, string Tree) range, CancellationToken token)
    {
        string[] args = ["diff", "--name-status", "--no-renames", "-z", range.Base, range.Tree, "--"];
        var output = await git.ReadAsync(main, args, token) ?? throw Error("worktree_diff_failed");
        var fields = output.Split('\0');
        string[] statsArgs = ["diff", "--numstat", "--no-ext-diff", "--no-textconv", "--no-renames", "-z", range.Base, range.Tree, "--"];
        var stats = await git.ReadAsync(main, statsArgs, token);
        var counts = ReadCounts(stats);
        var changes = new WorktreeChange[fields.Length / 2];
        for (var i = 0; i < changes.Length; i++)
        {
            var path = fields[i * 2 + 1];
            var (added, removed) = counts.GetValueOrDefault(path);
            changes[i] = new WorktreeChange(path, fields[i * 2][0]) { Added = added, Removed = removed };
        }

        return changes;
    }

    internal static Dictionary<string, (int? Added, int? Removed)> ReadCounts(string? output)
    {
        var counts = new Dictionary<string, (int?, int?)>(StringComparer.Ordinal);
        var rows = output?.Split('\0', StringSplitOptions.RemoveEmptyEntries) ?? [];
        for (var index = 0; index < rows.Length; index++)
        {
            var fields = rows[index].Split('\t', 3);
            if (fields.Length == 3)
            {
                counts[fields[2]] = (int.TryParse(fields[0], out var added) ? added : null,
                    int.TryParse(fields[1], out var removed) ? removed : null);
            }
        }
        return counts;
    }

    private async Task CheckMainAsync(WorktreeReview review, CancellationToken token)
    {
        var main = review.MainRoot;
        if (review.Target is null || review.Target != await CurrentBranchAsync(main, token) ||
            review.MainHead != await RequiredAsync(main, ["rev-parse", "HEAD"], token))
        {
            throw Error("worktree_target_changed");
        }

        await CheckOperationAsync(main, token);
        string[] args = ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignore-submodules=none"];
        if (await git.ReadAsync(main, args, token) != string.Empty)
        {
            throw Error("worktree_main_dirty");
        }
    }

    private async Task CheckOperationAsync(string cwd, CancellationToken token)
    {
        var directory = await RequiredAsync(cwd, ["rev-parse", "--absolute-git-dir"], token);
        string[] markers = ["MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "BISECT_START", "rebase-apply", "rebase-merge", "sequencer"];
        for (var i = 0; i < markers.Length; i++)
        {
            if (Path.Exists(Path.Combine(directory, markers[i])))
            {
                throw Error("worktree_git_operation");
            }
        }
    }

    private async Task<bool> IsAncestorAsync(string cwd, (string Ancestor, string Descendant) check, CancellationToken token)
    {
        var result = await git.RunAsync(cwd, (["merge-base", "--is-ancestor", check.Ancestor, check.Descendant], null), token);
        return result?.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw Error("worktree_merge_failed")
        };
    }

    private async Task<string?> CurrentBranchAsync(string cwd, CancellationToken token)
    {
        var branch = await git.ReadAsync(cwd, ["symbolic-ref", "--quiet", "HEAD"], token);
        return branch is not null && branch.StartsWith("refs/heads/", StringComparison.Ordinal) ? branch.Trim() : null;
    }

    private async Task<string> RequiredAsync(string cwd, string[] args, CancellationToken token)
    {
        var output = await git.ReadAsync(cwd, args, token);
        return output?.TrimEnd('\r', '\n') ?? throw Error("worktree_merge_failed");
    }

    private async Task RunCheckedAsync(string cwd, string[] args, CancellationToken token)
    {
        await RequiredAsync(cwd, args, token);
    }

    private async Task<string> RunIndexAsync(string cwd, (string[] Arguments, string Index) invocation, CancellationToken token)
    {
        var result = await git.RunAsync(cwd, invocation, token);
        return result is { ExitCode: 0, Output: { } output } ? output : throw Error("worktree_diff_failed");
    }

    private static bool SameSnapshot(WorktreeReview left, WorktreeReview right) =>
        WorkspacePaths.Equal(left.MainRoot, right.MainRoot) && left.Target == right.Target &&
        left.MainHead == right.MainHead && left.SessionHead == right.SessionHead && left.Tree == right.Tree;

    private static AgentBackendException Error(string code) => new(code, code);
}
