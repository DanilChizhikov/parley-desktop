using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LeadExecutionTests
{
    [TestMethod]
    public async Task ActualProviderTurnsOverlapAndExcludeOrdinaryProjectTurnUntilLastWorkerEnds()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyAsync(timeout.Token), timeout.Token);
    }

    [TestMethod]
    public async Task NativeParentUsesCodexProfileAndNormalPermissionsAndCapturesOnlySubmittedPlan()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyParentAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyParentAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var configurations = new ProjectConfigurations(folder.Path, secrets, new McpTransportFactory(processes, http));
        var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
        var profile = new BackendProfile(BackendKind.Codex) { Model = "configured-codex", Effort = "high" };
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var backend = new ParentBackend();
        await using var chat = new ProjectChat((folder.Path, saved, persistence), await persistence.AcquireAsync(saved, token),
            (selected => { Assert.AreEqual(profile, selected); return backend; }, configurations, configuration));
        Assert.IsTrue(chat.Start("Previous ordinary request", token));
        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }
        var previousRuntime = chat.Session.ActiveRuntime;
        await chat.SetPendingContextAsync("Prepared handoff text", token);
        await chat.PrepareLeadParentAsync(profile, PermissionMode.AcceptEdits, token);
        Assert.AreNotEqual(previousRuntime, chat.Session.ActiveRuntime);
        CollectionAssert.Contains(chat.Session.PreviousRuntimes.ToArray(), previousRuntime);
        StringAssert.Contains(chat.Session.PendingContext, "Prepared handoff text");
        Assert.IsTrue(chat.Transcript.Lines.Any(line => line.Content.ToString().Contains("Previous ordinary request", StringComparison.Ordinal)));
        chat.LeadPinned = true;
        var id = Guid.NewGuid();
        var direct = new ChatSubmission("Do this yourself", profile, PermissionMode.AcceptEdits) { LeadRequestId = id };
        var report = await chat.ExecuteLeadSupervisorAsync(direct, new LeadPlanCapture(id, [], true), token);
        Assert.AreEqual(TurnStatus.Completed, report.Status);
        Assert.IsNull(report.Plan);
        Assert.AreEqual(2, backend.Requests.Count);
        Assert.AreEqual(PermissionMode.AcceptEdits, backend.Requests[1].Mode);
        chat.SetSelection(profile, PermissionMode.Manual);
        id = Guid.NewGuid();
        var delegated = new ChatSubmission("Delegate this", profile, PermissionMode.Manual) { LeadRequestId = id };
        report = await chat.ExecuteLeadSupervisorAsync(delegated, new LeadPlanCapture(id, [], true), token);
        Assert.AreEqual(TurnStatus.Completed, report.Status);
        Assert.HasCount(1, report.Plan!);
        Assert.AreEqual(3, backend.Requests.Count);
        Assert.IsTrue(backend.Requests.All(request => request.Execution.Deadline == Timeout.InfiniteTimeSpan));
        Assert.IsTrue(backend.Requests.All(request => request.Execution.ToolDeadline == TimeSpan.FromSeconds(30)));
        Assert.AreEqual(PermissionMode.Manual, backend.Requests[2].Mode);
        Assert.IsTrue(backend.DuplicateDenied);
        Assert.IsTrue(backend.Disposals >= 2);
        using var ordinary = await persistence.LockProjectTurnAsync(token);
        return true;
    }

    [TestMethod]
    public async Task ParentRetainsPlanAcrossFollowUpAndBackgroundUnderExclusiveLease()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyLogicalParentAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyLogicalParentAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
        var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
        var initial = new BackendProfile(BackendKind.Claude);
        var profile = new BackendProfile(BackendKind.Codex);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(initial, token, (configuration.Skills, false, true));
        var backend = new LogicalParentBackend();
        await using var chat = new ProjectChat((folder.Path, saved, persistence), await persistence.AcquireAsync(saved, token),
            (_ => backend, configurations, configuration));
        var effective = await chat.PrepareLeadParentAsync(profile, PermissionMode.BypassPermissions, token);
        Assert.AreEqual(PermissionMode.Manual, effective);
        Assert.AreEqual(PermissionMode.Manual, chat.Session.NextMode);
        chat.LeadPinned = true;
        var id = Guid.NewGuid();
        var stale = new ChatSubmission("stale", profile, PermissionMode.BypassPermissions) { LeadRequestId = id };
        var rejected = await chat.ExecuteLeadSupervisorAsync(stale, new LeadPlanCapture(id, [], true), token);
        Assert.AreEqual(TurnStatus.Failed, rejected.Status);
        Assert.IsEmpty(backend.Turns);
        var submission = new ChatSubmission("multi", profile, PermissionMode.Manual) { LeadRequestId = id };
        var capture = new LeadPlanCapture(id, [], true);
        var executing = chat.ExecuteLeadSupervisorAsync(submission, capture, token);
        while (chat.Approval is null)
        {
            await Task.Delay(10, token);
        }
        chat.Approval.Respond(new ApprovalDecision(true) { UpdatedArgumentsJson = """{"answer":"yes"}""" });
        await backend.BackgroundStarted.Task.WaitAsync(token);
        var lockPending = persistence.LockProjectTurnAsync(token);
        Assert.IsFalse(lockPending.IsCompleted);
        Assert.IsFalse(executing.IsCompleted);
        Assert.AreEqual(0, backend.Disposals);
        backend.ReleaseBackground();
        var result = await executing.WaitAsync(token);
        Assert.AreEqual(TurnStatus.Completed, result.Status);
        Assert.IsNull(result.Error);
        Assert.HasCount(1, result.Plan!);
        Assert.HasCount(3, backend.Turns);
        Assert.IsTrue(backend.Turns[2].Continuation);
        Assert.AreEqual(1, backend.Disposals);
        using (await lockPending.WaitAsync(token)) { }
        id = Guid.NewGuid();
        var invalid = new ChatSubmission("invalid", profile, PermissionMode.Manual) { LeadRequestId = id };
        result = await chat.ExecuteLeadSupervisorAsync(invalid, new LeadPlanCapture(id, [], true), token);
        Assert.IsNotNull(result.Error);
        Assert.IsNull(result.Plan);
        return true;
    }

    private sealed class LogicalParentBackend : IAgentBackend, IBackgroundActivitySource
    {
        private IBackgroundActivityHost? _host;
        private bool _background;
        public bool HasPendingTurn { get; private set; }
        public IReadOnlyList<BackgroundTask> BackgroundTasks => _background ? [new("background", "local_agent", "finish work")] : [];
        internal List<TurnRequest> Turns { get; } = [];
        internal TaskCompletionSource BackgroundStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Disposals { get; private set; }
        public void AttachActivityHost(IBackgroundActivityHost? host) => _host = host;
        internal void ReleaseBackground()
        {
            _background = false;
            HasPendingTurn = true;
            _host?.OnBackgroundTasksChanged([]);
            _host?.OnBackgroundTurnPending();
        }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Turns.Add(request);
            if (request.Prompt == "invalid")
            {
                var rejected = await request.ToolPolicy!.DispatchAsync(new ToolCall("bad-final", DesktopSessionTools.SubmitLeadPlan, "{}"), (request.Mode, sink), token);
                Assert.IsTrue(rejected.IsError);
                await sink.PublishAsync(new TextDelta("No plan"), token);
                return;
            }
            if (Turns.Count == 1)
            {
                await sink.PublishAsync(new BackendSessionStarted("logical-parent"), token);
                var rejected = await request.ToolPolicy!.DispatchAsync(new ToolCall("bad", DesktopSessionTools.SubmitLeadPlan, "{}"), (request.Mode, sink), token);
                Assert.IsTrue(rejected.IsError);
                var question = new ToolCall("q", "AskUserQuestion", """{"questions":[{"id":"q","question":"Proceed?"}]}""") { IsDeferredQuestion = true };
                await sink.RequestApprovalAsync(question, token);
            }
            else if (Turns.Count == 2)
            {
                var call = new ToolCall("good", DesktopSessionTools.SubmitLeadPlan,
                    """{"tasks":[{"key":"one","title":"Work","brief":"Do work","role":"Worker","readOnly":false,"files":["a.txt"],"dependsOn":[]}]}""");
                var result = await request.ToolPolicy!.DispatchAsync(call, (request.Mode, sink), token);
                Assert.IsFalse(result.IsError);
                _background = true;
                _host?.OnBackgroundTasksChanged(BackgroundTasks);
                BackgroundStarted.TrySetResult();
            }
            else
            {
                HasPendingTurn = false;
                await sink.PublishAsync(new TextDelta("Background completed"), token);
            }
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return ValueTask.CompletedTask;
        }
    }

    [TestMethod]
    public async Task PinnedParentRotatesMcpCatalogForPlanAndApprovedContinuation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyCatalogAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyCatalogAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        var configFolder = Directory.CreateDirectory(Path.Combine(folder.Path, ".parley")).FullName;
        await File.WriteAllTextAsync(Path.Combine(configFolder, "mcp.json"),
            """{"mcpServers":{"fixture":{"transport":"stdio","command":"fixture"}}}""", token);
        var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(new DesktopProcessRunner()), new FixtureMcp());
        var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
        var profile = new BackendProfile(BackendKind.Codex);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var backend = new CatalogParentBackend();
        await using var chat = new ProjectChat((folder.Path, saved, persistence), await persistence.AcquireAsync(saved, token),
            (_ => backend, configurations, configuration));
        chat.SetMcpConsent(true);
        await chat.PrepareLeadParentAsync(profile, PermissionMode.Manual, token);
        chat.LeadPinned = true;
        var generations = new List<Guid>();
        chat.LeadGenerationChanged = generations.Add;
        var id = Guid.NewGuid();
        var initial = new ChatSubmission("initial", profile, PermissionMode.Manual) { LeadRequestId = id };
        var result = await chat.ExecuteLeadSupervisorAsync(initial, new LeadPlanCapture(id, [], true), token);
        Assert.AreEqual(TurnStatus.Completed, result.Status);
        Assert.IsNotNull(chat.Session.AppliedMcpRevision);
        chat.SetSelection(profile, PermissionMode.Plan);
        chat.PersistApprovedMode = mode => { chat.SetSelection(profile, mode); return Task.CompletedTask; };
        id = Guid.NewGuid();
        var plan = new ChatSubmission("plan", profile, PermissionMode.Plan) { LeadRequestId = id };
        var execution = chat.ExecuteLeadSupervisorAsync(plan, new LeadPlanCapture(id, [], false), token);
        while (chat.Approval is null)
        {
            await Task.Delay(10, token);
        }
        Assert.IsNull(chat.Session.AppliedMcpRevision);
        chat.Approval.Respond(new ApprovalDecision(true), PermissionMode.AcceptEdits);
        result = await execution.WaitAsync(token);
        Assert.AreEqual(TurnStatus.Completed, result.Status);
        Assert.HasCount(3, backend.Turns);
        Assert.AreEqual(PermissionMode.AcceptEdits, backend.Turns[2].Mode);
        Assert.HasCount(2, generations);
        Assert.AreEqual(chat.LeadGeneration, generations[^1]);
        Assert.AreNotEqual(generations[0], generations[1]);
        Assert.IsNotNull(chat.Session.AppliedMcpRevision);
        return true;
    }

    private sealed class CatalogParentBackend : IAgentBackend
    {
        internal List<TurnRequest> Turns { get; } = [];
        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Turns.Add(request);
            await sink.PublishAsync(new BackendSessionStarted("runtime-" + Turns.Count), token);
            if (request.Mode == PermissionMode.Plan)
            {
                var review = new ToolCall("plan", "ExitPlanMode", """{"plan":"Implement"}""") { IsPlanReview = true };
                await sink.RequestApprovalAsync(review, token);
            }
            await sink.PublishAsync(new TextDelta("Reply"), token);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixtureMcp : IMcpTransportFactory
    {
        public ValueTask<IMcpTransport> ConnectAsync(McpLaunch launch, CancellationToken token) =>
            ValueTask.FromResult<IMcpTransport>(new Transport());

        private sealed class Transport : IMcpTransport
        {
            private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task Closed => _closed.Task;
            public void UseProtocolVersion(string version) { }
            public Task<JObject> RequestAsync(JObject message, CancellationToken token)
            {
                var payload = (string?)message["method"] == "initialize"
                    ? """{"protocolVersion":"2025-11-25","capabilities":{"tools":{}},"serverInfo":{"name":"fixture","version":"1"}}"""
                    : """{"tools":[]}""";
                return Task.FromResult(new JObject { ["jsonrpc"] = "2.0", ["id"] = message["id"], ["result"] = JObject.Parse(payload) });
            }
            public Task NotifyAsync(JObject message, CancellationToken token) => Task.CompletedTask;
            public ValueTask DisposeAsync() { _closed.TrySetResult(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class ParentBackend : IAgentBackend
    {
        internal List<TurnRequest> Requests { get; } = [];
        internal bool DuplicateDenied { get; private set; }
        internal int Disposals { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            await sink.PublishAsync(new BackendSessionStarted("codex-" + Requests.Count), cancellationToken);
            if (request.Prompt.StartsWith("Delegate", StringComparison.Ordinal))
            {
                var call = new ToolCall("one", DesktopSessionTools.SubmitLeadPlan,
                    """{"tasks":[{"key":"one","title":"Work","brief":"Do work","role":"Worker","readOnly":false,"files":["a.txt"],"dependsOn":[]}]}""");
                var policy = request.ToolPolicy!;
                var result = await policy.DispatchAsync(call, (request.Mode, sink), cancellationToken);
                Assert.IsFalse(result.IsError);
                var duplicate = call with { Id = "two" };
                var repeated = await policy.DispatchAsync(duplicate, (request.Mode, sink), cancellationToken);
                DuplicateDenied = repeated.IsError;
            }
            await sink.PublishAsync(new TextDelta("Completed parent turn"), cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<bool> VerifyAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var otherFolder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var transports = new McpTransportFactory(processes, http);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var first = await persistence.CreateLeadWorkerAsync(profile, (configuration.Skills, null), token);
        var second = await persistence.CreateLeadWorkerAsync(profile, (configuration.Skills, null), token);
        var firstBackend = new GateBackend { HoldDisposal = true };
        var secondBackend = new GateBackend();
        await using var firstChat = new ProjectChat((folder.Path, first, persistence),
            await persistence.AcquireAsync(first, token), (_ => firstBackend, configurations, configuration));
        await using var secondChat = new ProjectChat((folder.Path, second, persistence),
            await persistence.AcquireAsync(second, token), (_ => secondBackend, configurations, configuration));
        var lease = new LeadExecutionLease((folder.Path, folder.Path), cancellation => persistence.LockLeadAsync(null, cancellation));
        using var firstLease = await lease.EnterAsync(token);
        using var secondLease = await lease.EnterAsync(token);
        var firstTurn = firstChat.ExecuteLeadAsync("first", firstLease, token);
        var secondTurn = secondChat.ExecuteLeadAsync("second", secondLease, token);
        await Task.WhenAll(firstBackend.Entered.Task, secondBackend.Entered.Task).WaitAsync(token);
        Assert.AreEqual(Timeout.InfiniteTimeSpan, firstBackend.Execution?.Deadline);
        Assert.AreEqual(Timeout.InfiniteTimeSpan, secondBackend.Execution?.Deadline);
        Assert.AreEqual(TimeSpan.FromSeconds(30), firstBackend.Execution?.ToolDeadline);
        Assert.AreEqual(TimeSpan.FromSeconds(30), secondBackend.Execution?.ToolDeadline);
        var ordinary = persistence.LockProjectTurnAsync(token);
        Assert.IsFalse(ordinary.IsCompleted);
        var otherPersistence = new ChatPersistence(otherFolder.Path, locks);
        await otherPersistence.CreateAsync(profile, token);
        using var independent = await otherPersistence.LockProjectTurnAsync(token);
        firstBackend.Release.TrySetResult();
        await firstBackend.Disposing.Task.WaitAsync(token);
        Assert.IsFalse(firstChat.CanCompose);
        Assert.IsFalse(firstChat.Start("ordinary while lead tears down", token));
        Assert.IsTrue(firstChat.PreventRetirement);
        var retiring = firstChat.DisposeAsync().AsTask();
        Assert.IsFalse(retiring.IsCompleted);
        Assert.IsFalse(ordinary.IsCompleted);
        firstBackend.DisposalRelease.TrySetResult();
        Assert.AreEqual(TurnStatus.Completed, (await firstTurn).Status);
        await retiring;
        firstLease.Dispose();
        Assert.IsFalse(ordinary.IsCompleted);
        secondChat.Cancel(false);
        Assert.AreEqual(TurnStatus.Cancelled, (await secondTurn).Status);
        secondLease.Dispose();
        using var acquired = await ordinary;
        return true;
    }

    private sealed class GateBackend : IAgentBackend
    {
        internal TurnExecutionOptions? Execution { get; private set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            Execution = request.Execution;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            await sink.PublishAsync(new TextDelta("Complete"), cancellationToken);
        }

        internal bool HoldDisposal { get; init; }
        internal TaskCompletionSource Disposing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource DisposalRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask DisposeAsync()
        {
            Disposing.TrySetResult();
            if (HoldDisposal)
            {
                await DisposalRelease.Task;
            }
        }
    }
}
