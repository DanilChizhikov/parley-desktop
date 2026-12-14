using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class WorktreeTests
{
    [TestMethod]
    [DataRow(1024 * 1024, true)]
    [DataRow(1024 * 1024 + 1, false)]
    public async Task GitReadReturnsOnlyCompleteOutputWithinLimit(int length, bool fits)
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var root = temp.Path;
        var git = new GitCommands(new DesktopProcessRunner());
        Assert.IsNotNull(await git.ReadAsync(root, ["init", "--quiet"], token));

        var contents = new string('x', length);
        var file = Path.Combine(root, "blob.txt");
        await File.WriteAllTextAsync(file, contents, token);
        var hash = await git.ReadAsync(root, ["hash-object", "-w", "--no-filters", "--", file], token);
        Assert.IsNotNull(hash);

        var output = await git.ReadAsync(root, ["cat-file", "blob", hash.Trim()], token);
        if (fits)
        {
            Assert.IsTrue(output == contents);
        }
        else
        {
            Assert.IsNull(output);
        }
    }

    [TestMethod]
    public async Task SessionRestoresVerifiedWorktreeAndRemovalKeepsHistory()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var root = temp.Path;
        var project = Directory.CreateDirectory(Path.Combine(root, "project")).FullName;
        var source = Path.Combine(project, "sample.txt");
        await File.WriteAllTextAsync(source, "original", token);
        var git = new GitCommands(new DesktopProcessRunner());
        Assert.IsNotNull(await git.ReadAsync(root, ["init", "--quiet"], token));
        Assert.IsNotNull(await git.ReadAsync(root, ["add", "project"], token));
        var commit = new[] { "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
            "-c", "commit.gpgSign=false", "commit", "-qm", "added worktree fixture" };
        Assert.IsNotNull(await git.ReadAsync(root, commit, token));

        var locks = new OperatingSystemSessionFileLocks();
        var worktrees = new GitWorktrees(new DesktopProcessRunner(), locks);
        var store = new ChatPersistence(project, locks, worktrees);
        var profile = new BackendProfile(BackendKind.Codex);
        var main = await store.CreateAsync(profile, token);
        await using (var mainAccess = await store.AcquireAsync(main, token))
        {
            Assert.AreEqual(project, mainAccess.Metadata.WorkingDirectory);
            Assert.IsFalse(ChatPersistence.HasWorktree(mainAccess.Metadata));
            Assert.IsFalse(Directory.Exists(Path.Combine(project, ".parley", "worktrees")));
        }

        var saved = await store.CreateAsync(profile, token, (null, true, false));
        var folder = GitWorktrees.WorktreeFolder(project, saved.Id);

        await using var access = await store.AcquireAsync(saved, token);
        var metadata = access.Metadata;
        var cwd = Path.Combine(folder, "project");
        Assert.AreEqual(cwd, metadata.WorkingDirectory);
        Assert.IsTrue(ChatPersistence.HasWorktree(metadata));
        Assert.IsTrue(await store.VerifyWorktreeAsync(metadata, token));
        Assert.AreEqual("original", await File.ReadAllTextAsync(Path.Combine(cwd, "sample.txt"), token));

        using (store.LockWorktree(metadata))
        {
            var busy = Assert.ThrowsExactly<AgentBackendException>(() => store.LockWorktree(metadata));
            Assert.AreEqual("worktree_busy", busy.Code);
            var changed = Path.Combine(cwd, "untracked.txt");
            await File.WriteAllTextAsync(changed, "keep", token);
            var dirty = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => store.RemoveWorktreeAsync(metadata, token));
            Assert.AreEqual("worktree_dirty", dirty.Code);
            Assert.IsTrue(File.Exists(changed));
            File.Delete(changed);
            await store.RemoveWorktreeAsync(metadata, token);
        }

        Directory.CreateDirectory(cwd);
        Assert.IsFalse(await store.VerifyWorktreeAsync(metadata, token));
        Assert.IsNotNull(await git.ReadAsync(root, ["rev-parse", "--verify", $"refs/heads/parley/session-{saved.Id:D}"], token));
        await using var reader = await new ChatPersistence(project, locks, worktrees).AcquireAsync(saved, token);
        Assert.AreEqual(metadata.Id, reader.Metadata.Id);
    }

    [TestMethod]
    public async Task UnsupportedWorkingDirectoryRetainsProjectStorage()
    {
        using var temp = new TemporaryDirectory();
        var locks = new OperatingSystemSessionFileLocks();
        var worktrees = new GitWorktrees(new DesktopProcessRunner(), locks);
        var store = new ChatPersistence(temp.Path, locks, worktrees);
        var profile = new BackendProfile(BackendKind.Claude);

        var error = await Assert.ThrowsExactlyAsync<AgentBackendException>(() =>
            store.CreateAsync(profile, default, (null, true, true)));
        Assert.AreEqual("worktree_create_failed", error.Code);
        var saved = await store.CreateAsync(profile, default);
        await using var access = await store.AcquireAsync(saved, default);

        Assert.AreEqual(temp.Path, access.Metadata.WorkingDirectory);
        Assert.IsFalse(ChatPersistence.HasWorktree(access.Metadata));
        Assert.IsFalse(await store.VerifyWorktreeAsync(access.Metadata, default));
    }
}
