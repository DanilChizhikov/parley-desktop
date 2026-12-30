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
public sealed class ApprovedModeChangeTests
{
    [TestMethod]
    public void AppliedModeChangesActualModeButDoesNotOverwriteNewerNextSelection()
    {
        var profile = new BackendProfile(BackendKind.Claude);
        var session = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow)
        {
            Mode = PermissionMode.Plan, NextMode = PermissionMode.Plan, NextProfile = profile
        };
        var change = new ApprovedModeChange(Guid.NewGuid(), PermissionMode.AcceptEdits, session) { Applied = true };
        Assert.AreEqual(PermissionMode.AcceptEdits, change.Apply(session).Mode);
        Assert.AreEqual(PermissionMode.AcceptEdits, change.Apply(session).NextMode);
        var newer = session with { NextMode = PermissionMode.Manual, SelectionRevision = Guid.NewGuid() };
        Assert.AreEqual(PermissionMode.AcceptEdits, change.Apply(newer).Mode);
        Assert.AreEqual(PermissionMode.Manual, change.Apply(newer).NextMode);
        var aba = newer with { NextMode = session.NextMode, SelectionRevision = Guid.NewGuid() };
        Assert.AreEqual(PermissionMode.Plan, change.Apply(aba).NextMode);
        Assert.AreEqual(aba.SelectionRevision, change.Apply(aba).SelectionRevision);
        Assert.AreEqual(PermissionMode.Plan, change.Apply(session, allowSelection: false).NextMode);
        var differentProvider = session with { NextProfile = new BackendProfile(BackendKind.OpenAi) };
        Assert.AreEqual(PermissionMode.Plan, (change with { Expected = differentProvider }).Apply(differentProvider).NextMode);
        var replaced = session with { RuntimeId = Guid.NewGuid() };
        Assert.AreEqual(replaced, change.Apply(replaced));
        Assert.AreEqual(PermissionMode.Plan, (change with { Applied = false }).Apply(session).Mode);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public async Task NativeClaudeModeIsPublishedDuringExecutionAndNewerManualChoiceIsPreserved(int scenario)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyAsync(scenario, timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyAsync(int scenario, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = new PreviewSecretStore();
        var configurations = new ProjectConfigurations(folder.Path, secrets, new McpTransportFactory(processes, http));
        var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
        var profile = new BackendProfile(BackendKind.Claude);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var created = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var saved = created with { Mode = PermissionMode.Plan, NextMode = PermissionMode.Plan, NextProfile = profile };
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new ControlledModeBackend();
        Func<BackendProfile, IAgentBackend> factory = _ => backend;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (factory, configurations, configuration));
        var persisted = saved;
        chat.PersistApprovedMode = change =>
        {
            persisted = change.Apply(persisted);
            return Task.FromResult(persisted);
        };
        try
        {
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan), token));
            while (chat.Approval is null)
                await Task.Delay(10, token);
            chat.Approval.Respond(new ApprovalDecision(true), PermissionMode.AcceptEdits);
            // The same UI dispatch can make newer explicit choices before async removal.
            if (scenario == 3)
            {
                Select(PermissionMode.Manual);
                Select(PermissionMode.Plan);
            }
            await backend.Approved.Task.WaitAsync(token);
            Assert.AreEqual(PermissionMode.Plan, chat.Session.Mode);
            if (scenario is 1 or 2)
                Select(PermissionMode.Manual);
            if (scenario == 2)
                Select(PermissionMode.Plan);
            backend.Release.TrySetResult();
            await backend.Applied.Task.WaitAsync(token);
            Assert.IsTrue(chat.IsRunning);
            Assert.AreEqual(PermissionMode.AcceptEdits, chat.Session.Mode);
            Assert.AreEqual(PermissionMode.AcceptEdits, persisted.Mode);
            var expected = scenario switch { 0 => PermissionMode.AcceptEdits, 1 => PermissionMode.Manual, _ => PermissionMode.Plan };
            Assert.AreEqual(expected, chat.Session.NextMode);
            Assert.AreEqual(expected, persisted.NextMode);
            backend.Finish.TrySetResult();
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
            Assert.AreEqual(expected, chat.Session.NextMode);
            Assert.AreEqual(persisted.SelectionRevision, chat.Session.SelectionRevision);
            return true;
        }
        finally
        {
            backend.Release.TrySetResult();
            backend.Finish.TrySetResult();
        }

        void Select(PermissionMode mode)
        {
            chat.SetSelection(profile, mode);
            persisted = persisted with { NextMode = mode, SelectionRevision = chat.Session.SelectionRevision };
        }
    }

    private sealed class ControlledModeBackend : IAgentBackend
    {
        internal TaskCompletionSource Approved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Applied { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            var call = new ToolCall("review", "ExitPlanMode", """{"plan":"Inspect and implement"}""") { IsPlanReview = true };
            var decision = await sink.RequestApprovalAsync(call, cancellationToken);
            Assert.IsTrue(decision.Allowed);
            Approved.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            await sink.PublishAsync(new PermissionModeApplied(PermissionMode.AcceptEdits), cancellationToken);
            Applied.TrySetResult();
            await Finish.Task.WaitAsync(cancellationToken);
            await sink.PublishAsync(new TextDelta("Done"), cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
