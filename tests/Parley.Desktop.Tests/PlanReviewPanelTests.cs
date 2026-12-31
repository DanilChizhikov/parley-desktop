using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PlanReviewPanelTests
{
    [TestMethod]
    public async Task NewPlanOpensOnceAndKeepsFeedbackOutsideChat()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("parley-plan-review-");
            var window = new MainWindow(folder.FullName, preview: true)
            {
                StartScenario = PreviewScenario.Plan, Width = 760, Height = 520
            };
            window.Show();
            try
            {
                var tabs = window.FindControl<SidePanelTabStrip>("DetailsTabs")!;
                var panel = window.FindControl<Grid>("SidePanel")!;
                var actions = window.FindControl<StackPanel>("PlanActions")!;
                var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
                while (actions.Children.Count == 0)
                    await Task.Delay(25, timeout.Token);

                Assert.IsTrue(panel.IsVisible);
                Assert.AreEqual(ChatDetailsSection.Plan, tabs.Selected);
                Assert.IsFalse(pane.InteractionCard.IsVisible);
                var feedback = actions.GetVisualDescendants().OfType<TextBox>().Single();
                feedback.Text = "Add tests";
                var close = window.FindControl<Button>("CloseDetailsButton")!;
                Click(close);
                await Task.Delay(150, timeout.Token);
                Assert.IsFalse(panel.IsVisible);
                var open = window.FindControl<Button>("ChatDetailsButton")!;
                Click(open);
                Assert.AreEqual("Add tests", actions.GetVisualDescendants().OfType<TextBox>().Single().Text);
                var label = UiText.Get("KeepPlanning");
                var revise = actions.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
                Click(revise);
                while (actions.Children.Count != 0)
                    await Task.Delay(25, timeout.Token);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    [TestMethod]
    public void CompletedPlanIsHiddenButOrdinaryProseAndFailedTurnsRemainVisible()
    {
        var transcript = new ChatTranscript();
        var turn = Guid.NewGuid();
        transcript.BeginTurn(turn, "Plan");
        transcript.HoldPlanResponse = true;
        const string text = "# Proposed changes";
        transcript.Publish(new BackendEventReceived(turn, new TextDelta(text)));
        var response = transcript.Lines.Last();
        Assert.IsTrue(response.PanelOnly);
        transcript.Publish(new BackendEventReceived(turn, new PlanModeResponseReported(text)));
        transcript.Publish(new TurnFinished(turn, TurnStatus.Completed));
        Assert.IsTrue(response.PanelOnly);
        Assert.AreEqual(text, transcript.LatestPlan);
        Assert.AreEqual(turn, transcript.ReviewableResponse);
        var next = Guid.NewGuid();
        transcript.BeginTurn(next, "Discuss");
        Assert.IsNull(transcript.ReviewableResponse);
        transcript.Publish(new BackendEventReceived(next, new TextDelta(text)));
        Assert.IsFalse(transcript.Lines.Last().PanelOnly);
        var failed = Guid.NewGuid();
        transcript.BeginTurn(failed, "Retry");
        transcript.HoldPlanResponse = true;
        transcript.Publish(new BackendEventReceived(failed, new TextDelta(text)));
        transcript.Publish(new TurnFinished(failed, TurnStatus.Failed));
        Assert.IsFalse(transcript.Lines.Last(line => line.Label == "SpeakerParley").PanelOnly);
    }

    [TestMethod]
    public void NativePlansAndRestoredApiPlansRemainInDetails()
    {
        var turn = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(turn, "Plan");
        var call = new ToolCall("a", "Plan", "{}");
        transcript.Publish(new BackendEventReceived(turn, new ToolStarted(call)));
        transcript.Publish(new BackendEventReceived(turn, new ToolCompleted("a", "Proposed change")));
        Assert.IsTrue(transcript.Lines.Last().PanelOnly);
        var restored = new ChatTranscript();
        restored.Restore(new SessionHistoryEntry(1, new SessionRecord("turn_started", turn) { Prompt = "Plan" }));
        restored.Restore(new SessionHistoryEntry(2, new SessionRecord("text", turn) { Text = "Proposal" }));
        restored.Restore(new SessionHistoryEntry(3, new SessionRecord("openai_round", turn) { Code = "plan_mode_response", Text = "Proposal" }));
        restored.Restore(new SessionHistoryEntry(4, new SessionRecord("turn_finished", turn) { Status = "Completed" }));
        Assert.IsTrue(restored.Lines.Last().PanelOnly);
        Assert.IsNull(restored.ReviewableResponse);
    }

    [TestMethod]
    public async Task CompletedApiPlanRequiresAttentionUntilTheNextTurn()
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var transports = new McpTransportFactory(processes, http);
        var secrets = OsSecretStore.Create(processes);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.OpenAi);
        var token = CancellationToken.None;
        var saved = await persistence.CreateAsync(profile, token);
        saved = saved with { Mode = PermissionMode.Plan };
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var access = await persistence.AcquireAsync(saved, token);
        Func<BackendProfile, IAgentBackend> backend = _ => throw new InvalidOperationException();
        var project = (folder.Path, saved, persistence);
        var runtime = (backend, configurations, configuration);
        await using var chat = new ProjectChat(project, access, runtime);
        var turn = Guid.NewGuid();
        chat.Transcript.BeginTurn(turn, "Plan");
        var response = new PlanModeResponseReported("Read the project.");
        var message = new BackendEventReceived(turn, response);
        chat.Transcript.Publish(message);
        Assert.AreEqual(ProjectStatus.Idle, chat.Status);
        var finished = new TurnFinished(turn, TurnStatus.Completed);
        chat.Transcript.Publish(finished);
        Assert.AreEqual(ProjectStatus.NeedsInput, chat.Status);
        var followUp = Guid.NewGuid();
        chat.Transcript.BeginTurn(followUp, "Revise");
        Assert.AreEqual(ProjectStatus.Idle, chat.Status);
    }

    [TestMethod]
    public async Task EditQueuedDuringApiPlanCannotRunBeforeExplicitReview()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var transports = new McpTransportFactory(processes, http);
            var secrets = OsSecretStore.Create(processes);
            var configurations = new ProjectConfigurations(folder.Path, secrets, transports);
            var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
            var profile = new BackendProfile(BackendKind.OpenAi);
            var saved = await persistence.CreateAsync(profile, token);
            saved = saved with { Mode = PermissionMode.Plan };
            var configuration = await configurations.LoadAsync(folder.Path, token);
            var access = await persistence.AcquireAsync(saved, token);
            var backend = new QueuedPlanBackend();
            Func<BackendProfile, IAgentBackend> create = _ => backend;
            await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (create, configurations, configuration));
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan), token));
            await backend.Entered.Task.WaitAsync(token);
            Assert.IsTrue(chat.Start(new ChatSubmission("Queued edit", profile, PermissionMode.AcceptEdits), token));
            backend.Release.TrySetResult();
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.IsTrue(chat.HasResponseReview);
            Assert.AreEqual(ProjectStatus.NeedsInput, chat.Status);
            Assert.HasCount(1, backend.Turns);
            Assert.AreEqual(1, chat.QueuedCount);
            await chat.SendPendingAsync(chat.Outbox.Items.Single(), () => Task.FromResult(true));
            Assert.HasCount(1, backend.Turns);
            var turn = chat.Transcript.ReviewableResponse!.Value;
            var wrong = new ChatSubmission("Wrong provider", new BackendProfile(BackendKind.Claude), PermissionMode.AcceptEdits);
            Assert.IsFalse(chat.StartReviewedResponse(turn, wrong, token));
            Assert.IsFalse(chat.StartReviewedResponse(Guid.NewGuid(), new ChatSubmission("Wrong turn", profile, PermissionMode.AcceptEdits), token));
            Assert.IsTrue(chat.StartReviewedResponse(turn, new ChatSubmission("Implement the plan.", profile, PermissionMode.Manual), token));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.HasCount(3, backend.Turns);
            Assert.AreEqual("Implement the plan.", backend.Turns[1].Prompt);
            Assert.AreEqual(PermissionMode.Manual, backend.Turns[1].Mode);
            Assert.AreEqual("Queued edit", backend.Turns[2].Prompt);
            Assert.AreEqual(PermissionMode.AcceptEdits, backend.Turns[2].Mode);
            Assert.IsFalse(chat.HasResponseReview);
            Assert.IsEmpty(chat.Outbox.Items);
            return true;
        }, token);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task NegativeReviewWithoutNewPlanKeepsQueuedEditBlocked(bool failure, bool cancelBeforeStart)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var transports = new McpTransportFactory(processes, http);
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), transports);
            var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
            var profile = new BackendProfile(BackendKind.OpenAi);
            var saved = await persistence.CreateAsync(profile, token);
            saved = saved with { Mode = PermissionMode.Plan };
            var configuration = await configurations.LoadAsync(folder.Path, token);
            var access = await persistence.AcquireAsync(saved, token);
            var backend = new QueuedPlanBackend(failure);
            await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (_ => backend, configurations, configuration));
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan), token));
            await backend.Entered.Task.WaitAsync(token);
            Assert.IsTrue(chat.Start(new ChatSubmission("Unapproved queued edit", profile, PermissionMode.AcceptEdits), token));
            backend.Release.TrySetResult();
            while (chat.IsRunning)
                await Task.Delay(10, token);
            var turn = chat.ResponseReviewTurn!.Value;
            using var revision = CancellationTokenSource.CreateLinkedTokenSource(token);
            if (cancelBeforeStart)
                revision.Cancel();
            Assert.IsTrue(chat.StartReviewedResponse(turn, new ChatSubmission("Keep planning", profile, PermissionMode.Plan), revision.Token));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            var expected = cancelBeforeStart ? 1 : 2;
            Assert.HasCount(expected, backend.Turns);
            Assert.AreEqual(1, chat.QueuedCount);
            Assert.IsTrue(chat.HasResponseReview);
            Assert.IsFalse(chat.CanApproveResponseReview);
            Assert.AreEqual(turn, chat.ResponseReviewTurn);
            Assert.IsFalse(chat.StartReviewedResponse(turn, new ChatSubmission("Implement rejected plan", profile, PermissionMode.AcceptEdits), token));
            await chat.SendPendingAsync(chat.Outbox.Items.Single(item => item.Submission.Prompt == "Unapproved queued edit"), () => Task.FromResult(true));
            Assert.HasCount(expected, backend.Turns);
            Assert.IsTrue(chat.DiscardResponseReview(turn));
            Assert.HasCount(expected, backend.Turns);
            if (cancelBeforeStart)
                return true;
            await chat.SendPendingAsync(chat.Outbox.Items.Single(item => item.Submission.Prompt == "Unapproved queued edit"), () => Task.FromResult(true));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.HasCount(3, backend.Turns);
            Assert.AreEqual("Unapproved queued edit", backend.Turns[2].Prompt);
            return true;
        }, token);
    }

    [TestMethod]
    public async Task ReadOnlyOpenAiLeadWorkerCanRunTwoSequentialPlanTurns()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
            var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
            var profile = new BackendProfile(BackendKind.OpenAi);
            var configuration = await configurations.LoadAsync(folder.Path, token);
            var saved = await persistence.CreateLeadWorkerAsync(profile, (configuration.Skills, null), token);
            saved = saved with { Mode = PermissionMode.Plan, LeadReadOnly = true };
            var backend = new QueuedPlanBackend();
            backend.Release.TrySetResult();
            await using var chat = new ProjectChat((folder.Path, saved, persistence), await persistence.AcquireAsync(saved, token),
                (_ => backend, configurations, configuration));
            var lease = new LeadExecutionLease((folder.Path, folder.Path), cancellation => persistence.LockLeadAsync(null, cancellation));
            using (var first = await lease.EnterAsync(token))
                Assert.AreEqual(TurnStatus.Completed, (await chat.ExecuteLeadAsync("First plan", first, token)).Status);
            Assert.IsFalse(chat.HasPendingResponseReview);
            using (var second = await lease.EnterAsync(token))
                Assert.AreEqual(TurnStatus.Completed, (await chat.ExecuteLeadAsync("Second plan", second, token)).Status);
            Assert.HasCount(2, backend.Turns);
            return true;
        }, token);
    }

    private sealed class QueuedPlanBackend(bool? revisionFails = null) : IAgentBackend
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<TurnRequest> Turns { get; } = [];

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            Turns.Add(request);
            if (Turns.Count == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                await sink.PublishAsync(new BackendSessionStarted("same-session"), cancellationToken);
                await sink.PublishAsync(new TextDelta("Proposed plan"), cancellationToken);
                await sink.PublishAsync(new PlanModeResponseReported("Proposed plan"), cancellationToken);
                return;
            }
            if (Turns.Count == 2 && revisionFails == true)
                throw new AgentBackendException("synthetic_failure", "Synthetic review failure");
            await sink.PublishAsync(new TextDelta("Completed"), cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static void Click(Button button)
    {
        var click = new RoutedEventArgs(Button.ClickEvent);
        button.RaiseEvent(click);
    }
}
