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
