using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Skills;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class WorktreeMergeTests
{
    [TestMethod]
    public async Task NamedWorktreeUsesTheSelectedBaseAndReopensWithTheSameBranch()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        await repo.GitAsync(repo.Main, "branch", "preview-base");
        var baseCommit = await repo.GitAsync(repo.Main, "rev-parse", "preview-base");
        await File.WriteAllTextAsync(Path.Combine(repo.Main, "newer.txt"), "newer\n", repo.Token);
        await repo.CommitAsync(repo.Main);

        var processes = new DesktopProcessRunner();
        var locks = new OperatingSystemSessionFileLocks();
        var worktrees = new GitWorktrees(processes, locks);
        var persistence = new ChatPersistence(repo.Main, locks, worktrees);
        var profile = new BackendProfile(BackendKind.Codex);
        var configurationFiles = new ConfigurationFiles();
        var loader = new SkillCatalogLoader(configurationFiles);
        var paths = new SkillCatalogPaths(repo.Main, Path.Combine(repo.Main, "skills"));
        var skills = await loader.LoadAsync(paths, repo.Token);
        var start = new WorktreeStart("preview-base", "parley/design-review");
        var saved = await persistence.CreateWorktreeAsync(profile, (skills, start), repo.Token);
        await using var access = await persistence.AcquireAsync(saved, repo.Token);
        var metadata = access.Metadata;
        var session = new SessionWorktree(saved.Id, metadata.WorkingDirectory, saved.WorktreeBranch);
        Assert.AreEqual(start.Branch, saved.WorktreeBranch);
        Assert.AreEqual(baseCommit, await repo.GitAsync(session.Cwd, "rev-parse", "HEAD"));
        Assert.IsTrue(await worktrees.VerifyAsync(repo.Main, session, repo.Token));
        Assert.IsFalse(await worktrees.VerifyAsync(repo.Main, session with { Branch = null }, repo.Token));
    }

    [TestMethod]
    public async Task LeadWorkerSharesVerifiedParentWorktreeAndOtherWorktreesStayIndependent()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var processes = new DesktopProcessRunner();
        var locks = new OperatingSystemSessionFileLocks();
        var worktrees = new GitWorktrees(processes, locks);
        var persistence = new ChatPersistence(repo.Main, locks, worktrees);
        var profile = new BackendProfile(BackendKind.Codex);
        var loader = new SkillCatalogLoader(new ConfigurationFiles());
        var skills = await loader.LoadAsync(new SkillCatalogPaths(repo.Main, Path.Combine(repo.Main, "skills")), repo.Token);
        var parent = await persistence.CreateWorktreeAsync(profile, (skills, new WorktreeStart("main", "parley/lead-parent")), repo.Token);
        await using var parentAccess = await persistence.AcquireAsync(parent, repo.Token);
        var shared = new SessionWorktree(parent.Id, parentAccess.Metadata.WorkingDirectory, parent.WorktreeBranch);
        var worker = await persistence.CreateLeadWorkerAsync(profile, (skills, shared), repo.Token);
        await using var access = await persistence.AcquireAsync(worker, repo.Token);
        Assert.AreEqual(shared.Cwd, access.Metadata.WorkingDirectory);
        Assert.AreEqual(parent.Id, worker.LeadWorktreeOwner);
        Assert.IsTrue(await persistence.VerifyLeadWorktreeAsync(access.Metadata, worker, repo.Token));
        Assert.IsFalse(ChatPersistence.HasWorktree(access.Metadata));
        var lease = new LeadExecutionLease((repo.Main, shared.Cwd), token => persistence.LockLeadAsync(shared, token));
        using var first = await lease.EnterAsync(repo.Token);
        using var second = await lease.EnterAsync(repo.Token);
        Assert.ThrowsExactly<AgentBackendException>(() => worktrees.Lock(repo.Main, parent.Id));
        using var independent = worktrees.Lock(repo.Main, repo.Session.Id);
        using var main = await persistence.LockProjectTurnAsync(repo.Token);
        first.Dispose();
        Assert.ThrowsExactly<AgentBackendException>(() => worktrees.Lock(repo.Main, parent.Id));
        second.Dispose();
        using var freed = worktrees.Lock(repo.Main, parent.Id);
    }

    [TestMethod]
    public async Task DiscardingAnUnregisteredChatRemovesOnlyItsWorktreeAndBranch()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var processes = new DesktopProcessRunner();
        var locks = new OperatingSystemSessionFileLocks();
        var worktrees = new GitWorktrees(processes, locks);
        var persistence = new ChatPersistence(repo.Main, locks, worktrees);
        var profile = new BackendProfile(BackendKind.Codex);
        var configurationFiles = new ConfigurationFiles();
        var loader = new SkillCatalogLoader(configurationFiles);
        var paths = new SkillCatalogPaths(repo.Main, Path.Combine(repo.Main, "skills"));
        var skills = await loader.LoadAsync(paths, repo.Token);
        var start = new WorktreeStart("main", "parley/discard");
        var saved = await persistence.CreateWorktreeAsync(profile, (skills, start), repo.Token);
        var folder = GitWorktrees.WorktreeFolder(repo.Main, saved.Id);
        Assert.IsTrue(Directory.Exists(folder));

        await persistence.DiscardCreatedAsync(saved);

        Assert.IsFalse(Directory.Exists(folder));
        Assert.IsTrue(Directory.Exists(repo.Cwd));
        var branches = await repo.GitAsync(repo.Main, "for-each-ref", "--format=%(refname:short)", "refs/heads/");
        Assert.IsFalse(branches.Split('\n').Contains(start.Branch));
        Assert.IsTrue(branches.Split('\n').Contains(GitWorktrees.Branch(repo.Session.Id)));
    }

    [TestMethod]
    public async Task ReadingSnapshotsDoesNotCompeteWithTheSessionTurnLock()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var locks = new OperatingSystemSessionFileLocks();
        var processes = new DesktopProcessRunner();
        var worktrees = new GitWorktrees(processes, locks);
        var session = new SessionWorktree(repo.Session.Id, repo.Cwd);
        var file = Path.Combine(repo.Cwd, "modified.txt");
        await File.WriteAllTextAsync(file, "updated\n", repo.Token);

        using var gate = worktrees.Lock(repo.Main, session.Id);
        var snapshot = await repo.Merge.SnapshotAsync(repo.Main, session, repo.Token);
        var capture = await repo.Merge.CaptureAsync(repo.Main, session, repo.Token);

        Assert.AreEqual("modified.txt", snapshot.Changes.Single().Path);
        Assert.AreEqual(snapshot.Tree, capture.Tree);
    }

    [TestMethod]
    public void ParsesNumstatForBinaryFilesAndPathsContainingTabs()
    {
        var counts = WorktreeMerge.ReadCounts("3\t2\tname\twith-tab.txt\0-\t-\timage.png\0");
        Assert.AreEqual(((int?)3, (int?)2), counts["name\twith-tab.txt"]);
        Assert.AreEqual(((int?)null, (int?)null), counts["image.png"]);
    }

    [TestMethod]
    public async Task SavedChangesAppearInReviewAndFastForwardTheCurrentBranch()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        await File.WriteAllTextAsync(Path.Combine(repo.Cwd, "modified.txt"), "updated\n");
        await File.WriteAllTextAsync(Path.Combine(repo.Cwd, "[added].txt"), "new\n");
        await File.WriteAllTextAsync(Path.Combine(repo.Cwd, "ignored.log"), "local\n");
        File.Delete(Path.Combine(repo.Cwd, "deleted.txt"));

        var review = await repo.ReviewAsync();
        CollectionAssert.AreEquivalent(new[] { "A [added].txt", "D deleted.txt", "M modified.txt" },
            review.Changes.Select(change => $"{change.Status} {change.Path}").ToArray());
        var added = review.Changes.Single(change => change.Status == 'A');
        var patch = await repo.Merge.PatchAsync(review, added, repo.Token);
        StringAssert.Contains(patch!, "+new");
        Assert.AreEqual(review.SessionHead, (await repo.GitAsync(repo.Cwd, "rev-parse", "HEAD")).Trim());

        Assert.IsTrue(await repo.ApplyAsync(review));

        Assert.AreEqual("updated\n", await File.ReadAllTextAsync(Path.Combine(repo.Main, "modified.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(repo.Main, "[added].txt")));
        Assert.IsFalse(File.Exists(Path.Combine(repo.Main, "deleted.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(repo.Main, "ignored.log")));
        Assert.AreEqual(await repo.GitAsync(repo.Cwd, "rev-parse", "HEAD"), await repo.GitAsync(repo.Main, "rev-parse", "HEAD"));
        Assert.IsTrue(Directory.Exists(repo.Cwd));
        Assert.AreEqual(0, (await repo.ReviewAsync()).Changes.Count);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DivergenceMergesOnlyWhenTheThreeWayMergeIsClean(bool conflict)
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var name = conflict ? "modified.txt" : "main.txt";
        await File.WriteAllTextAsync(Path.Combine(repo.Main, name), "main\n");
        await repo.CommitAsync(repo.Main);
        var pending = Path.Combine(repo.Cwd, "modified.txt");
        await File.WriteAllTextAsync(pending, "session\n");
        var review = await repo.ReviewAsync();

        if (conflict)
        {
            var error = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => repo.ApplyAsync(review));
            Assert.AreEqual("worktree_merge_conflict", error.Code);
            Assert.AreEqual("session\n", await File.ReadAllTextAsync(pending));
            Assert.AreEqual("main\n", await File.ReadAllTextAsync(Path.Combine(repo.Main, name)));
            Assert.AreEqual(review.SessionHead, (await repo.GitAsync(repo.Cwd, "rev-parse", "HEAD")).Trim());
            Assert.AreEqual(review.MainHead, (await repo.GitAsync(repo.Main, "rev-parse", "HEAD")).Trim());
            Assert.AreEqual(string.Empty, await repo.GitAsync(repo.Main, "status", "--porcelain"));
            return;
        }

        Assert.IsTrue(await repo.ApplyAsync(review));
        var parents = (await repo.GitAsync(repo.Main, "show", "-s", "--format=%P")).Trim().Split(' ');
        Assert.AreEqual(2, parents.Length);
        Assert.AreEqual(review.MainHead, parents[0]);
        Assert.AreEqual("main\n", await File.ReadAllTextAsync(Path.Combine(repo.Main, name)));
        Assert.AreEqual("session\n", await File.ReadAllTextAsync(Path.Combine(repo.Main, "modified.txt")));
    }

    [TestMethod]
    public async Task DirtyMainStaleReviewAndUnsavedBuffersBlockMerge()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var source = Path.Combine(repo.Cwd, "modified.txt");
        await File.WriteAllTextAsync(source, "session\n");
        var review = await repo.ReviewAsync();
        var untracked = Path.Combine(repo.Main, "untracked.txt");
        await File.WriteAllTextAsync(untracked, "keep\n");
        var error = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => repo.ApplyAsync(review));
        Assert.AreEqual("worktree_main_dirty", error.Code);
        File.Delete(untracked);

        error = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => repo.ApplyAsync(review, canApply: false));
        Assert.AreEqual("worktree_review_stale", error.Code);

        await repo.GitAsync(repo.Main, "switch", "-c", "other");
        error = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => repo.ApplyAsync(review));
        Assert.AreEqual("worktree_review_stale", error.Code);
        Assert.AreEqual("session\n", await File.ReadAllTextAsync(source));
        Assert.AreEqual(review.SessionHead, (await repo.GitAsync(repo.Cwd, "rev-parse", "HEAD")).Trim());
        Assert.AreEqual(review.MainHead, (await repo.GitAsync(repo.Main, "rev-parse", "HEAD")).Trim());
    }

    [TestMethod]
    [DataRow(TurnStatus.Completed, true)]
    [DataRow(TurnStatus.Failed, false)]
    [DataRow(TurnStatus.Cancelled, false)]
    [DataRow(TurnStatus.TimedOut, false)]
    [DataRow(TurnStatus.RateLimited, false)]
    public async Task AutoMergeRequiresNewChangesAndSuccessfulCompletion(TurnStatus status, bool shouldMerge)
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var applications = 0;
        var automatic = new WorktreeAutoMerge(repo.Merge, async (review, _) =>
        {
            applications++;
            await repo.ApplyAsync(review);
        });
        var before = await automatic.CaptureAsync(repo.Main, repo.Session, repo.Token);
        await automatic.CompleteAsync(repo.Main, (repo.Session, before, TurnStatus.Completed), repo.Token);
        Assert.AreEqual(0, applications);

        var path = Path.Combine(repo.Cwd, "modified.txt");
        await File.WriteAllTextAsync(path, "automatic\n");
        await automatic.CompleteAsync(repo.Main, (repo.Session, before, status), repo.Token);

        Assert.AreEqual(shouldMerge ? 1 : 0, applications);
        var target = Path.Combine(repo.Main, "modified.txt");
        Assert.AreEqual(shouldMerge ? "automatic\n" : "original\n", await File.ReadAllTextAsync(target));
    }

    [TestMethod]
    public async Task RejectedAutomaticMergeLeavesChangesForManualReview()
    {
        using var repo = new Repository();
        await repo.InitializeAsync();
        var attempts = 0;
        var automatic = new WorktreeAutoMerge(repo.Merge, async (review, _) =>
        {
            attempts++;
            await repo.ApplyAsync(review);
        });
        var before = await automatic.CaptureAsync(repo.Main, repo.Session, repo.Token);
        await File.WriteAllTextAsync(Path.Combine(repo.Cwd, "modified.txt"), "session\n");
        await File.WriteAllTextAsync(Path.Combine(repo.Main, "dirty.txt"), "untracked\n");
        await automatic.CompleteAsync(repo.Main, (repo.Session, before, TurnStatus.Completed), repo.Token);
        Assert.AreEqual(1, attempts);
        Assert.AreEqual(1, (await repo.ReviewAsync()).Changes.Count);

        var next = await automatic.CaptureAsync(repo.Main, repo.Session, repo.Token);
        await automatic.CompleteAsync(repo.Main, (repo.Session, next, TurnStatus.Completed), repo.Token);
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    [DataRow(false, (byte)AutoMergeMode.None, false)]
    [DataRow(false, (byte)AutoMergeMode.On, true)]
    [DataRow(false, (byte)AutoMergeMode.Off, false)]
    [DataRow(true, (byte)AutoMergeMode.None, true)]
    [DataRow(true, (byte)AutoMergeMode.On, true)]
    [DataRow(true, (byte)AutoMergeMode.Off, false)]
    public void SessionOverrideTakesPrecedence(bool enabled, byte mode, bool expected)
    {
        var preferences = new WorkspacePreferences { AutoMerge = enabled };
        Assert.AreEqual(expected, preferences.AllowsAutoMerge((AutoMergeMode)mode));
    }

    private sealed class Repository : IDisposable
    {
        private readonly TemporaryDirectory _temp = new();
        private readonly CancellationTokenSource _deadline = new(TimeSpan.FromSeconds(45));
        private readonly OperatingSystemSessionFileLocks _locks = new();
        private readonly GitWorktrees _worktrees;

        internal WorktreeMerge Merge { get; }
        internal string Main => _temp.Path;
        internal CancellationToken Token => _deadline.Token;
        internal (Guid Id, string Cwd) Session { get; private set; }
        internal string Cwd => Session.Cwd;

        internal Repository()
        {
            var processes = new DesktopProcessRunner();
            _worktrees = new GitWorktrees(processes, _locks);
            Merge = new WorktreeMerge(_worktrees.Commands, _worktrees, _locks);
        }

        public void Dispose()
        {
            _deadline.Dispose();
            _temp.Dispose();
        }

        internal async Task InitializeAsync()
        {
            await GitAsync(Main, "init", "--initial-branch=main", "--quiet");
            await GitAsync(Main, "config", "user.name", "Fixture");
            await GitAsync(Main, "config", "user.email", "fixture@example.invalid");
            await GitAsync(Main, "config", "commit.gpgSign", "false");
            await GitAsync(Main, "config", "core.autocrlf", "false");
            await File.WriteAllTextAsync(Path.Combine(Main, ".gitignore"), "*.log\n", Token);
            await File.WriteAllTextAsync(Path.Combine(Main, "modified.txt"), "original\n", Token);
            await File.WriteAllTextAsync(Path.Combine(Main, "deleted.txt"), "original\n", Token);
            await CommitAsync(Main);
            var persistence = new ChatPersistence(Main, _locks, _worktrees);
            var profile = new BackendProfile(BackendKind.Codex);
            var saved = await persistence.CreateAsync(profile, Token, (null, true, false));
            Session = (saved.Id, GitWorktrees.WorktreeFolder(Main, saved.Id));
            Assert.AreEqual(string.Empty, await GitAsync(Main, "status", "--porcelain"));
        }

        internal async Task CommitAsync(string cwd)
        {
            await GitAsync(cwd, "add", "-A");
            await GitAsync(cwd, "commit", "-qm", "saved worktree fixture");
        }

        internal Task<WorktreeReview> ReviewAsync() => Merge.ReviewAsync(Main, Session, Token);

        internal Task<bool> ApplyAsync(WorktreeReview review, bool canApply = true)
        {
            var request = (Session, review, (Func<bool>)(() => canApply));
            return Merge.ApplyAsync(Main, request, Token);
        }

        internal async Task<string> GitAsync(string cwd, params string[] args)
        {
            var output = await _worktrees.Commands.ReadAsync(cwd, args, Token);
            Assert.IsNotNull(output, string.Join(' ', args));
            return output;
        }
    }
}
