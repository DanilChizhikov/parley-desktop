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
public sealed class TurnDurationTests
{
    [TestMethod]
    [DataRow((int)BackendKind.Codex, false)]
    [DataRow((int)BackendKind.Claude, false)]
    [DataRow((int)BackendKind.OpenAi, false)]
    [DataRow((int)BackendKind.Codex, true)]
    [DataRow((int)BackendKind.Claude, true)]
    [DataRow((int)BackendKind.OpenAi, true)]
    public async Task PlanCanWaitWithoutATurnDeadlineAndStillBeStopped(int provider, bool stop)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var scenario = ((BackendKind)provider, stop);
        await DialogTests.RunAsync(() => VerifyAsync(scenario, guard.Token), guard.Token);
    }

    private static async Task<bool> VerifyAsync((BackendKind Kind, bool Stop) scenario, CancellationToken token)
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
        var backend = new DelayedPlanBackend();
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (_ => backend, configurations, configuration));
        var submission = new ChatSubmission("Prepare a plan", profile, PermissionMode.Plan);
        Assert.IsTrue(chat.Start(submission, token));
        var execution = await backend.Entered.Task.WaitAsync(token);
        Assert.AreEqual(Timeout.InfiniteTimeSpan, execution.Deadline);
        Assert.AreEqual(TimeSpan.FromSeconds(30), execution.ToolDeadline);
        var defaults = new TurnExecutionOptions();
        Assert.AreEqual(defaults.StallAfter, execution.StallAfter);
        Assert.AreEqual(defaults.HeartbeatInterval, execution.HeartbeatInterval);
        Assert.IsTrue(chat.IsRunning);

        backend.ReleasePlan.TrySetResult();
        while (chat.Approval is null && chat.IsRunning)
        {
            await Task.Delay(10, token);
        }

        var approval = chat.Approval;
        Assert.IsNotNull(approval);
        Assert.IsTrue(approval.Call.IsPlanReview);
        StringAssert.Contains(approval.Call.ArgumentsJson, "Inspect the project");
        Assert.IsTrue(chat.IsRunning);
        if (scenario.Stop)
        {
            chat.Cancel(false);
        }
        else
        {
            var decision = new ApprovalDecision(false);
            approval.Respond(decision);
        }

        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }

        var expected = scenario.Stop ? TurnStatus.Cancelled : TurnStatus.Completed;
        Assert.AreEqual(expected, chat.LastTurnStatus);
        Assert.AreEqual(scenario.Stop, backend.CancellationObserved);
        Assert.IsNull(chat.Approval);
        Assert.IsEmpty(chat.Outbox.Items);
        return true;
    }

    private sealed class DelayedPlanBackend : IAgentBackend
    {
        internal TaskCompletionSource<TurnExecutionOptions> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleasePlan { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool CancellationObserved { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Entered.TrySetResult(request.Execution);
            try
            {
                await ReleasePlan.Task.WaitAsync(token);
                var plan = new ToolCall("plan", "ExitPlanMode", """{"plan":"Inspect the project"}""") { IsPlanReview = true };
                await sink.RequestApprovalAsync(plan, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                CancellationObserved = true;
                throw;
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
