using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class WorkspaceTests
{
    [TestMethod]
    public async Task IndependentWindowsDoNotOverwriteEachOthersProjects()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var locks = new OperatingSystemSessionFileLocks();
        var first = new WorkspaceStore(temp.Path, locks);
        var second = new WorkspaceStore(temp.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        var projectA = new WorkspaceProject(Path.Combine(temp.Path, "a"), profile);
        var projectB = new WorkspaceProject(Path.Combine(temp.Path, "b"), profile);
        await Task.WhenAll(
            first.UpdateAsync(state => state.Put(projectA), deadline.Token),
            second.UpdateAsync(state => state.Put(projectB), deadline.Token));

        var restored = await second.ReadAsync(deadline.Token);

        Assert.AreEqual(2, restored.Projects.Count);
        Assert.AreEqual(projectA.Root, restored.Find(projectA.Root)?.Root);
        Assert.AreEqual(projectB.Root, restored.Find(projectB.Root)?.Root);
    }

    [TestMethod]
    public async Task ChatHistoryCanBeReadUnderAnotherOwnerAndTakeoverInvalidatesTheOldLease()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var locks = new OperatingSystemSessionFileLocks();
        var first = new ChatPersistence(temp.Path, locks);
        var second = new ChatPersistence(temp.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        var saved = await first.CreateAsync(profile, deadline.Token);
        await using var writer = await first.AcquireAsync(saved, deadline.Token);
        await using var reader = await second.AcquireAsync(saved, deadline.Token);
        Assert.IsTrue(writer.IsWritable);
        Assert.IsFalse(reader.IsWritable);

        var transcript = new ChatTranscript();
        var host = new ChatHost(_ => ValueTask.CompletedTask, (_, _) => ValueTask.CompletedTask);
        var backend = new FixtureBackend();
        await using var session = new AgentSession(backend, host, writer.CreateBinding());
        var request = new TurnRequest("Hello", writer.Metadata.CreateContext());
        var result = await session.RunTurnAsync(request, deadline.Token);
        Assert.AreEqual(TurnStatus.Completed, result.Status);
        await foreach (var entry in reader.ReadHistoryAsync(cancellationToken: deadline.Token))
        {
            transcript.Restore(entry);
        }

        Assert.AreEqual(2, transcript.Lines.Count);
        Assert.AreEqual("Hello", transcript.Lines[0].Content.ToString());
        Assert.AreEqual("Hello back", transcript.Lines[1].Content.ToString());
        await using var takeover = await second.TakeoverAsync(reader.ActiveLease!, deadline.Token);
        Assert.IsTrue(takeover.IsWritable);
        await Assert.ThrowsExactlyAsync<SessionOwnershipException>(
            () => writer.EnsureWritableAsync(deadline.Token).AsTask());
        await using var stale = await second.TakeoverAsync(reader.ActiveLease!, deadline.Token);
        Assert.IsFalse(stale.IsWritable);
    }

    private sealed class FixtureBackend : IAgentBackend
    {
        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            var delta = new TextDelta("Hello back");
            await sink.PublishAsync(delta, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
