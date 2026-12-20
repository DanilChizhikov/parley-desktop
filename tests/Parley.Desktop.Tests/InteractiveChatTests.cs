using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class InteractiveChatTests
{
    [TestMethod]
    [DataRow((int)BackendKind.Codex, false)]
    [DataRow((int)BackendKind.Claude, false)]
    [DataRow((int)BackendKind.Claude, true)]
    public async Task ApprovalRunsBeforeTheQueueWithoutDuplicatingWork(int provider, bool native)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Func<Task<bool>> verify = () => VerifyAsync((BackendKind)provider, native, timeout.Token);
        await DialogTests.RunAsync(verify, timeout.Token);
    }

    private static async Task<bool> VerifyAsync(BackendKind kind, bool native, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var transports = new McpTransportFactory(processes, http);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(kind);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new PlanBackend(native);
        Func<BackendProfile, IAgentBackend> create = _ => backend;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (create, configurations, configuration));
        var file = new ChatAttachment("requirements.md", "original requirements", null);
        var plan = new ChatSubmission("Plan", profile, PermissionMode.Plan) { Attachments = [file] };
        Assert.IsTrue(chat.Start(plan, token));
        while (chat.Approval == null && chat.IsRunning)
        {
            await Task.Delay(10, token);
        }
        Assert.IsNotNull(chat.Approval);
        Assert.IsTrue(chat.Start("First queued", token));
        Assert.IsTrue(chat.Start("Second queued", token));
        Assert.AreEqual(2, chat.QueuedCount);
        var decision = new ApprovalDecision(true);
        chat.Approval.Respond(decision, PermissionMode.AcceptEdits);
        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }
        Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
        var turns = backend.Turns;
        Assert.HasCount(native ? 3 : 4, turns);
        StringAssert.Contains(turns[0].Prompt, "original requirements");
        if (!native)
        {
            Assert.AreEqual("Implement the plan.", turns[1].Prompt);
            Assert.AreEqual(PermissionMode.AcceptEdits, turns[1].Mode);
        }
        Assert.AreEqual("First queued", turns[^2].Prompt);
        Assert.AreEqual("Second queued", turns[^1].Prompt);
        Assert.IsTrue(turns.Skip(1).All(turn => turn.Session.BackendSessionId == "same-session"));
        Assert.IsEmpty(chat.Outbox.Items);
        return true;
    }

    private sealed class PlanBackend(bool native) : IAgentBackend
    {
        internal List<TurnRequest> Turns { get; } = [];

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            Turns.Add(request);
            if (Turns.Count == 1)
            {
                var session = new BackendSessionStarted("same-session");
                await sink.PublishAsync(session, cancellationToken);
                var review = new ToolCall("plan", "ExitPlanMode", """{"plan":"Implement"}""") { IsPlanReview = true };
                var decision = await sink.RequestApprovalAsync(review, cancellationToken);
                if (native && decision.Allowed)
                {
                    var call = new ToolCall("write", "Edit", "{}");
                    var started = new ToolStarted(call);
                    await sink.PublishAsync(started, cancellationToken);
                    var done = new ToolCompleted(call.Id, "Edited", false);
                    await sink.PublishAsync(done, cancellationToken);
                }
                return;
            }
            var reply = new TextDelta("Complete");
            await sink.PublishAsync(reply, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
