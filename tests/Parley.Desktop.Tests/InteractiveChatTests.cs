using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Claude;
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
    [DataRow((int)BackendKind.Codex, false, false)]
    [DataRow((int)BackendKind.Claude, false, false)]
    [DataRow((int)BackendKind.Claude, true, false)]
    [DataRow((int)BackendKind.Claude, true, true)]
    public async Task ApprovalRunsBeforeTheQueueWithoutDuplicatingWork(int provider, bool native, bool textOnly)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var scenario = ((BackendKind)provider, native, textOnly);
        Func<Task<bool>> verify = () => VerifyAsync(scenario, timeout.Token);
        await DialogTests.RunAsync(verify, timeout.Token);
    }

    [TestMethod]
    public async Task ClosingWhileWaitingForTheProjectRestoresUndeliveredText()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        Func<Task<bool>> verify = () => VerifyRecoveryAsync(token);
        await DialogTests.RunAsync(verify, token);
    }

    [TestMethod]
    public async Task NativeSharedProjectTurnPreventsDetachInAnotherWorkspace()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            var projectRoot = Directory.CreateDirectory(Path.Combine(folder.Path, "shared")).FullName;
            var connected = Directory.CreateDirectory(Path.Combine(folder.Path, "connected")).FullName;
            var other = Directory.CreateDirectory(Path.Combine(folder.Path, "other")).FullName;
            var roots = ProjectFolder.Add(ProjectFolder.Add([], connected), other);
            var profile = new BackendProfile(BackendKind.Claude);
            var project = new WorkspaceProject(projectRoot, profile) { Folders = roots };
            var locks = new OperatingSystemSessionFileLocks();
            var store = new WorkspaceStore(folder.Path, locks);
            var independent = new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
            await store.UpdateAsync(state => state.Put(project), token);
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
            var persistence = new ChatPersistence(projectRoot, locks);
            var configuration = await configurations.LoadAsync(projectRoot, token);
            var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
            var access = await persistence.AcquireAsync(saved, token);
            var backend = new BlockingBackend();
            await using var chat = new ProjectChat((projectRoot, saved, persistence), access, (_ => backend, configurations, configuration))
            {
                ProjectFolders = new ProjectFolderAccess(project, store)
            };
            Assert.IsTrue(chat.Start("turn", token));
            try
            {
                await backend.Entered.Task.WaitAsync(token);
                await Assert.ThrowsExactlyAsync<IOException>(() => independent.UpdateAsync(state =>
                    state.Put(project with { Folders = [roots[1]] }), token));
                await Assert.ThrowsExactlyAsync<IOException>(() => independent.UpdateAsync(state => state.Remove(projectRoot), token));
            }
            finally { backend.Release.TrySetResult(); }
            while (chat.IsRunning) await Task.Delay(10, token);
            Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
            await independent.UpdateAsync(state => state.Put(project with { Folders = [roots[1]] }), token);
            Assert.IsTrue(chat.Start("stale", token));
            while (chat.IsRunning) await Task.Delay(10, token);
            Assert.AreEqual(1, backend.Calls);
            Assert.AreNotEqual(TurnStatus.Completed, chat.LastTurnStatus);
            return true;
        }, token);
    }

    [TestMethod]
    public async Task SharedProjectNativeProposalRetirementKeepsMembershipUntilBackendJoin()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            var root = Directory.CreateDirectory(Path.Combine(folder.Path, "shared")).FullName;
            var connected = Directory.CreateDirectory(Path.Combine(folder.Path, "connected")).FullName;
            var other = Directory.CreateDirectory(Path.Combine(folder.Path, "other")).FullName;
            var roots = ProjectFolder.Add(ProjectFolder.Add([], connected), other);
            var profile = new BackendProfile(BackendKind.Claude);
            var project = new WorkspaceProject(root, profile) { Folders = roots };
            var locks = new OperatingSystemSessionFileLocks();
            var store = new WorkspaceStore(folder.Path, locks);
            var independent = new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
            await store.UpdateAsync(state => state.Put(project), token);
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
            var persistence = new ChatPersistence(root, locks);
            var configuration = await configurations.LoadAsync(root, token);
            var options = new ChatOptions { Planning = PlanningStyle.ProposalReview };
            var saved = (await persistence.CreateAsync(profile, token, (configuration.Skills, false, true))) with { Mode = PermissionMode.Plan, Options = options };
            var backend = new RetiringSharedBackend();
            await using var chat = new ProjectChat((root, saved, persistence), await persistence.AcquireAsync(saved, token),
                (_ => backend, configurations, configuration)) { ProjectFolders = new ProjectFolderAccess(project, store) };
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan) { Options = options }, token));
            try
            {
                while (chat.Approval is null && chat.IsRunning) await Task.Delay(10, token);
                var pending = chat.Approval;
                Assert.IsNotNull(pending);
                Assert.IsTrue(chat.DiscardNativeProposalReview(pending));
                await backend.JoinEntered.Task.WaitAsync(token);
                Assert.IsTrue(chat.IsRunning);
                await Assert.ThrowsExactlyAsync<IOException>(() => independent.UpdateAsync(state =>
                    state.Put(project with { Folders = [roots[1]] }), token));
                await Assert.ThrowsExactlyAsync<IOException>(() => independent.UpdateAsync(state => state.Remove(root), token));
            }
            finally { backend.ReleaseJoin.TrySetResult(); }
            while (chat.IsRunning) await Task.Delay(10, token);
            Assert.IsFalse(chat.RetiredRuntimeQuarantined);
            Assert.IsTrue(chat.CanSend);
            await independent.UpdateAsync(state => state.Put(project with { Folders = [roots[1]] }), token);
            return true;
        }, token);
    }

    private sealed class RetiringSharedBackend : IAgentBackend
    {
        internal TaskCompletionSource JoinEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseJoin { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            await sink.PublishAsync(new BackendSessionStarted("shared-plan"), token);
            var decision = await sink.RequestApprovalAsync(new ToolCall("plan", "ExitPlanMode", """{"plan":"# Premature prose"}""") { IsPlanReview = true }, token);
            Assert.IsFalse(decision.Allowed);
        }

        public async ValueTask DisposeAsync()
        {
            JoinEntered.TrySetResult();
            await ReleaseJoin.Task;
        }
    }

    private sealed class BlockingBackend : IAgentBackend
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Calls++;
            await sink.PublishAsync(new BackendSessionStarted("shared-session"), token);
            Entered.TrySetResult();
            await Release.Task.WaitAsync(token);
            await sink.PublishAsync(new TextDelta("Complete"), token);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task<bool> VerifyRecoveryAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var transports = new McpTransportFactory(processes, http);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new PlanBackend((BackendKind.Claude, false, false));
        Func<BackendProfile, IAgentBackend> create = _ => backend;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (create, configurations, configuration));
        using var projectTurn = await persistence.LockProjectTurnAsync(token);
        var drafts = new List<string>();
        chat.RestoreDraft = submission => drafts.Add(submission.Prompt);
        Assert.IsTrue(chat.Start("waiting", token));
        Assert.IsTrue(chat.Start("queued", token));

        await chat.StopSendingAsync();

        Assert.IsEmpty(backend.Turns);
        Assert.AreEqual(TurnStatus.Cancelled, chat.LastTurnStatus);
        Assert.AreEqual("waiting", drafts.Single());
        Assert.AreEqual("queued", chat.Outbox.Undelivered().Single().Prompt);
        return true;
    }

    private static async Task<bool> VerifyAsync((BackendKind Kind, bool Native, bool TextOnly) scenario, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var transports = new McpTransportFactory(processes, http);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(scenario.Kind);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new PlanBackend(scenario);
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
        Assert.HasCount(scenario.Native ? 3 : 4, turns);
        StringAssert.Contains(turns[0].Prompt, "original requirements");
        if (!scenario.Native)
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

    private sealed class PlanBackend((BackendKind Kind, bool Native, bool TextOnly) scenario) : IAgentBackend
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
                if (scenario.Native && decision.Allowed)
                {
                    if (scenario.TextOnly)
                    {
                        var answer = new TextDelta("Written here");
                        await sink.PublishAsync(answer, cancellationToken);
                    }
                    else
                    {
                        var call = new ToolCall("write", "Edit", "{}");
                        var started = new ToolStarted(call);
                        await sink.PublishAsync(started, cancellationToken);
                        var done = new ToolCompleted(call.Id, "Edited", false);
                        await sink.PublishAsync(done, cancellationToken);
                    }
                }
                else if (scenario.Kind == BackendKind.Claude && decision.Allowed)
                {
                    var notice = new BackendNotice(ClaudeCodeBackend.PlanRestartNotice, string.Empty);
                    await sink.PublishAsync(notice, cancellationToken);
                }
                return;
            }
            var reply = new TextDelta("Complete");
            await sink.PublishAsync(reply, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
