using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Skills;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatContinuityTests
{
    [TestMethod]
    public async Task AProviderSwitchUsesNewMetadataAndKeepsPreviousHistoryUnderTheSameChat()
    {
        using var folder = new TemporaryDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var locks = new OperatingSystemSessionFileLocks();
        var store = new ChatPersistence(folder.Path, locks);
        var source = new BackendProfile(BackendKind.Claude);
        var chat = await store.CreateAsync(source, timeout.Token, (null, false, true));
        await using var access = await store.AcquireAsync(chat, timeout.Token);
        var host = new ChatHost(_ => ValueTask.CompletedTask, (_, _) => ValueTask.CompletedTask);
        await using var agent = new AgentSession(new EchoBackend(), host, access.CreateBinding());
        var request = new TurnRequest("First question", access.Metadata.CreateContext());
        await agent.RunTurnAsync(request, timeout.Token);
        var catalog = new SkillCatalogLoader(new ConfigurationFiles());
        var paths = new SkillCatalogPaths(folder.Path, Path.Combine(folder.Path, "skills"));
        var skills = await catalog.LoadAsync(paths, timeout.Token);
        var transcript = new ChatTranscript();
        await foreach (var entry in access.ReadHistoryAsync(cancellationToken: timeout.Token))
        {
            transcript.Restore(entry);
        }

        var target = new BackendProfile(BackendKind.Codex);
        var switched = await store.CreateRuntimeAsync(chat, (target, access.Metadata, skills, transcript.Context()), timeout.Token);
        await using var current = await store.AcquireAsync(switched, timeout.Token);
        Assert.AreEqual(chat.Id, switched.Id);
        Assert.AreNotEqual(access.Metadata.Id, current.Metadata.Id);
        Assert.AreEqual("codex", current.Metadata.Backend);
        Assert.AreEqual(folder.Path, current.Metadata.WorkingDirectory);
        Assert.AreEqual("User: First question\nAssistant: Reply", switched.PendingContext);
        Assert.AreEqual(chat.Id, switched.PreviousRuntimes.Single());
        Assert.IsTrue(current.IsWritable);
    }

    [TestMethod]
    public async Task ChatsInOneDirectoryShareTheExecutionGate()
    {
        using var folder = new TemporaryDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var locks = new OperatingSystemSessionFileLocks();
        var first = new ChatPersistence(folder.Path, locks);
        var second = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        await first.CreateAsync(profile, timeout.Token, (null, false, true));
        var gate = await first.LockProjectTurnAsync(timeout.Token);
        try
        {
            using var wait = new CancellationTokenSource();
            var pending = second.LockProjectTurnAsync(wait.Token);
            Assert.IsFalse(pending.IsCompleted);
            wait.Cancel();
            var cancelled = await Assert.ThrowsAsync<OperationCanceledException>(() => pending.WaitAsync(timeout.Token));
            Assert.AreEqual(wait.Token, cancelled.CancellationToken);
        }
        finally
        {
            gate.Dispose();
        }

        using var acquired = await second.LockProjectTurnAsync(timeout.Token);
    }

    private sealed class EchoBackend : IAgentBackend
    {
        public Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            var response = new TextDelta("Reply");
            return sink.PublishAsync(response, cancellationToken).AsTask();
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
