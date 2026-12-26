using Microsoft.VisualStudio.TestTools.UnitTesting;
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
        id = Guid.NewGuid();
        var delegated = new ChatSubmission("Delegate this", profile, PermissionMode.Manual) { LeadRequestId = id };
        report = await chat.ExecuteLeadSupervisorAsync(delegated, new LeadPlanCapture(id, [], true), token);
        Assert.AreEqual(TurnStatus.Completed, report.Status);
        Assert.HasCount(1, report.Plan!);
        Assert.AreEqual(3, backend.Requests.Count);
        Assert.AreEqual(PermissionMode.Manual, backend.Requests[2].Mode);
        Assert.IsTrue(backend.DuplicateDenied);
        Assert.IsTrue(backend.Disposals >= 2);
        using var ordinary = await persistence.LockProjectTurnAsync(token);
        return true;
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
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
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
