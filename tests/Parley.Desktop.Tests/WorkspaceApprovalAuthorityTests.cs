using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class WorkspaceApprovalAuthorityTests
{
    [TestMethod]
    public async Task ApprovalAdmissionAndConcurrentRevocationShareExactWorkspaceLock()
    {
        using var folder = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var locks = new OperatingSystemSessionFileLocks();
        var first = new WorkspaceStore(folder.Path, locks);
        var second = new WorkspaceStore(folder.Path, locks);
        var project = new WorkspaceProject(Path.Combine(folder.Path, "project"), new BackendProfile(BackendKind.Claude))
        { AllowRules = [new ToolAllowRule("Bash", "fixture")] };
        var revision = Guid.NewGuid();
        await first.UpdateAsync(state => state.Put(project) with { Preferences = state.Preferences with
            { AutoApprovalPolicy = ChatAutoApprovalPolicy.AllowAllOrdinary, AutoApprovalPolicyRevision = revision } }, token);

        var verified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var admitted = false;
        var approval = first.AuthorizeApprovalAsync(state =>
        {
            Assert.IsFalse(writerEntered.Task.IsCompleted);
            Assert.AreEqual(revision, state.Preferences.AutoApprovalPolicyRevision);
            Assert.HasCount(1, state.Find(project.Root)!.AllowRules);
            admitted = true;
            return true;
        }, async cancellation =>
        {
            verified.TrySetResult();
            await release.Task.WaitAsync(cancellation);
        }, token);
        await verified.Task.WaitAsync(token);
        var revokedRevision = Guid.NewGuid();
        var revoke = second.UpdateAsync(state =>
        {
            writerEntered.TrySetResult();
            Assert.IsTrue(admitted);
            return state.Put(project with { AllowRules = [] }) with { Preferences = state.Preferences with
                { AutoApprovalPolicy = ChatAutoApprovalPolicy.ExistingRules, AutoApprovalPolicyRevision = revokedRevision } };
        }, token);
        Assert.IsFalse(writerEntered.Task.IsCompleted);
        release.TrySetResult();
        Assert.IsTrue(await approval);
        await revoke;
        Assert.IsFalse(await first.AuthorizeApprovalAsync(state =>
            state.Preferences.AutoApprovalPolicyRevision == revision || state.Find(project.Root)!.AllowRules.Count > 0,
            _ => ValueTask.CompletedTask, token));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task IsolatedProfileRevocationNeverAdmitsApproval(bool revokeOnAcquire)
    {
        using var folder = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var locks = new OperatingSystemSessionFileLocks();
        await new WorkspaceStore(folder.Path, locks).UpdateAsync(state => state, deadline.Token);
        var authorized = true;
        var verificationCalled = false;
        var admitted = false;
        void RequireAuthority()
        {
            if (!authorized)
                throw new IOException("The live test profile changed.");
        }
        var revokingLocks = new CallbackSessionFileLocks(locks, () =>
        {
            if (revokeOnAcquire)
                authorized = false;
        });
        var store = new WorkspaceStore(folder.Path, revokingLocks, RequireAuthority);
        await Assert.ThrowsAsync<IOException>(() => store.AuthorizeApprovalAsync(_ =>
        {
            admitted = true;
            return true;
        }, async cancellation =>
        {
            verificationCalled = true;
            await Task.Yield();
            cancellation.ThrowIfCancellationRequested();
            authorized = false;
        }, deadline.Token));
        Assert.AreEqual(!revokeOnAcquire, verificationCalled);
        Assert.IsFalse(admitted);
        using var lease = locks.TryAcquire(Path.Combine(folder.Path, "workspace.lock"));
        Assert.IsNotNull(lease);
    }

    private sealed class CallbackSessionFileLocks(ISessionFileLocks locks, Action acquired) : ISessionFileLocks
    {
        public IDisposable? TryAcquire(string path)
        {
            var lease = locks.TryAcquire(path);
            if (lease is not null)
                acquired();
            return lease;
        }
    }

    [TestMethod]
    [DataRow("{")]
    [DataRow("null")]
    public async Task MalformedWorkspaceNeverCallsApprovalAdmission(string content)
    {
        using var folder = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var store = new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "workspace.json"), content, deadline.Token);
        var called = false;
        Task<bool> Authorize() => store.AuthorizeApprovalAsync(_ =>
        {
            called = true;
            return true;
        }, _ => ValueTask.CompletedTask, deadline.Token);
        if (content == "null")
            await Assert.ThrowsAsync<InvalidDataException>(Authorize);
        else
            await Assert.ThrowsAsync<JsonException>(Authorize);
        Assert.IsFalse(called);
    }
}
