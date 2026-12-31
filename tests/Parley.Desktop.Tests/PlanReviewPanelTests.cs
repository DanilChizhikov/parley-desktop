using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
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

    private static void Click(Button button)
    {
        var click = new RoutedEventArgs(Button.ClickEvent);
        button.RaiseEvent(click);
    }
}
