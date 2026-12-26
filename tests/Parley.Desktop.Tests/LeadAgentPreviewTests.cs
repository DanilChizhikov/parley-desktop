using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LeadAgentPreviewTests
{
    [TestMethod]
    public async Task LeadWorkspaceRemainsSeparateAndNewRequestRunsWhileBlocked()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(() => VerifyAsync(timeout.Token), timeout.Token);
    }

    [TestMethod]
    public async Task LeadConversationAndStatusRemainVisibleWhenOtherSplitPaneFocused()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(() => VerifySplitAsync(timeout.Token), timeout.Token);
    }

    [TestMethod]
    public async Task StoppedIncompleteLedgerAllowsOrdinaryProviderSwitchAndRetainsItsTasks()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(() => VerifyStoppedAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyStoppedAsync(CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("parley-lead-stop-");
        var window = new MainWindow(directory.FullName, preview: true)
        {
            StartScenario = PreviewScenario.Lead, StartScreen = "lead", Width = 1440, Height = 900
        };
        window.Show();
        try
        {
            await WaitAsync(() => HasText(window, "1 / 3 tasks accepted") && HasText(window, "Blocked"), token);
            var store = new WorkspaceStore(directory.FullName, new OperatingSystemSessionFileLocks());
            var initial = await store.ReadAsync(token);
            var project = initial.Projects.Single();
            var id = project.LeadRuns.Keys.Single();
            var parent = project.Sessions.Single(session => session.Id == id);
            var stop = window.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible && Equals(button.Content, "Stop orchestrating"));
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!(await store.ReadAsync(token)).Projects.Single().LeadRuns[id].PausedCleanly)
            {
                await Task.Delay(50, token);
            }
            var tabs = window.FindControl<TabControl>("ProjectPane")!;
            tabs.SelectedItem = window.FindControl<TabItem>("ChatTab")!;
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            await WaitAsync(() => pane.ProviderPicker.IsEnabled && pane.PromptInput.IsEnabled, token);
            var alternative = pane.ProviderPicker.ItemsSource!.OfType<BackendProfile>().First(item =>
                item.Kind != parent.Profile.Kind && item.Kind is BackendKind.Claude or BackendKind.Codex);
            pane.ProviderPicker.SelectedItem = alternative;
            while ((await store.ReadAsync(token)).Projects.Single().Sessions.Single(session => session.Id == id).NextProfile?.Kind != alternative.Kind)
            {
                await Task.Delay(50, token);
            }
            await WaitAsync(() => pane.PromptInput.IsEnabled, token);
            pane.PromptInput.Text = "Ordinary chat after stopping the lead.";
            pane.SendButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WorkspaceProject current;
            do
            {
                await Task.Delay(50, token);
                current = (await store.ReadAsync(token)).Projects.Single();
            }
            while (current.Sessions.Single(session => session.Id == id).ActiveRuntime == parent.ActiveRuntime);
            Assert.AreEqual(alternative.Kind, current.Sessions.Single(session => session.Id == id).Profile.Kind);
            Assert.IsTrue(current.LeadRuns[id].PausedCleanly);
            Assert.HasCount(3, current.LeadRuns[id].Tasks);
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<bool> VerifySplitAsync(CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("parley-lead-split-");
        var window = new MainWindow(directory.FullName, preview: true)
        {
            StartScenario = PreviewScenario.Lead, StartSplit = true, Width = 1440, Height = 900
        };
        window.Show();
        try
        {
            var active = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            await WaitAsync(() => active.LeadConversationHost.Children.Count > 2 &&
                window.GetVisualDescendants().OfType<SplitChatPane>().Any(), token);
            var other = window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane;
            await WaitAsync(() => active.PromptInput.IsEnabled && other.PromptInput.IsEnabled, token);
            Assert.IsTrue(other.PromptInput.Focus());
            await WaitAsync(() => !active.LeadConversationHost.IsVisible &&
                window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane.LeadConversationHost.IsVisible, token);
            other = window.GetVisualDescendants().OfType<SplitChatPane>().Single().Pane;
            Assert.IsFalse(other.ChatLanding.IsVisible);
            Assert.IsTrue(other.LeadStatusHost.IsVisible);
            await WaitAsync(() => other.Messages.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Any(block => block.Text?.Contains("Improve composer layout", StringComparison.Ordinal) == true), token);
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task<bool> VerifyAsync(CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("parley-lead-preview-");
        var window = new MainWindow(directory.FullName, preview: true)
        {
            StartScenario = PreviewScenario.Lead, StartScreen = "lead", StartTheme = DesktopTheme.Dark,
            Width = 1440, Height = 900
        };
        window.Show();
        try
        {
            var lead = window.FindControl<TabItem>("LeadTab")!;
            var chat = window.FindControl<TabItem>("ChatTab")!;
            var tabs = window.FindControl<TabControl>("ProjectPane")!;
            await WaitAsync(() => lead.IsEffectivelyVisible && ReferenceEquals(tabs.SelectedItem, lead) &&
                HasText(window, "Resolve minimum supported width"), token);
            await WaitAsync(() => HasText(window, "Blocked") && HasText(window, "1 / 3 tasks accepted"), token);
            tabs.SelectedItem = chat;
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            await WaitAsync(() => pane.PromptInput.IsEnabled && HasSelectableText(window, "Improve composer layout") &&
                pane.LeadConversationHost.Children.Count > 2, token);
            Assert.IsFalse(pane.ChatLanding.IsVisible);
            var store = new WorkspaceStore(directory.FullName, new OperatingSystemSessionFileLocks());
            WorkspaceProject initial;
            do
            {
                await Task.Delay(50, token);
                initial = (await store.ReadAsync(token)).Projects.Single();
            }
            while (!initial.LeadRuns.Values.Single().Tasks.Any(row => row.Status == LeadTaskStatus.Blocked) ||
                initial.LeadRuns.Values.Single().Tasks.Any(row => row.Status is LeadTaskStatus.Running or LeadTaskStatus.Review));
            var parentId = initial.LeadRuns.Keys.Single();
            var parent = initial.Sessions.Single(session => session.Id == parentId);
            Assert.AreEqual(BackendKind.Codex, parent.Profile.Kind);
            Assert.AreEqual(BackendKind.Codex, initial.LeadRuns[parentId].Settings.Worker.Kind);
            var childCount = initial.Sessions.Count(session => session.ParentChat == parentId);
            pane.PromptInput.Text = "Please do this yourself directly.";
            pane.SendButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WorkspaceProject afterDirect;
            var attempt = 0;
            do
            {
                await Task.Delay(50, token);
                afterDirect = (await store.ReadAsync(token)).Projects.Single();
                var recorded = afterDirect.LeadRuns[parentId].Requests.FirstOrDefault(item => item.Prompt == "Please do this yourself directly.");
                Assert.IsTrue(recorded?.Error is null, recorded?.Error);
                Assert.IsTrue(++attempt < 200, "Direct request did not complete: " + window.FindControl<TextBlock>("WorkspaceError")!.Text);
            }
            while (!afterDirect.LeadRuns[parentId].Requests.Any(item => item.Direct));
            await WaitAsync(() => HasSelectableText(window, "Handled directly by Codex"), token);
            Assert.AreEqual(childCount, afterDirect.Sessions.Count(session => session.ParentChat == parentId));
            Assert.HasCount(3, afterDirect.LeadRuns[parentId].Tasks);
            pane.PromptInput.Text = "Inspect README separately.";
            var click = new RoutedEventArgs(Button.ClickEvent);
            pane.SendButton.RaiseEvent(click);
            await WaitAsync(() => HasSelectableText(window, "Inspect README separately."), token);
            tabs.SelectedItem = lead;
            await WaitAsync(() => HasText(window, "Inspect README separately.") &&
                HasText(window, "2 / 4 tasks accepted"), token);
            window.Width = 760;
            window.Height = 600;
            window.UpdateLayout();
            await Task.Delay(100, token);
            Assert.IsTrue(lead.IsEffectivelyVisible);
            Assert.IsFalse(window.FindControl<Grid>("SidePanel")!.IsVisible);
            Assert.IsTrue(HasText(window, "Resolve minimum supported width"));
            var graph = window.FindControl<Button>("AgentsRailButton")!;
            var openGraph = new RoutedEventArgs(Button.ClickEvent);
            graph.RaiseEvent(openGraph);
            var graphHost = window.FindControl<ContentControl>("AgentGraphHost")!;
            await WaitAsync(() => graphHost.IsEffectivelyVisible, token);
            Assert.IsNotNull(graphHost.Content);
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static bool HasSelectableText(MainWindow window, string text) =>
        window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(block => block.IsEffectivelyVisible &&
            (block.Text?.Contains(text, StringComparison.Ordinal) == true ||
                block.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Any(run => run.Text?.Contains(text, StringComparison.Ordinal) == true) == true));

    private static bool HasText(MainWindow window, string text) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text?.Contains(text,
            StringComparison.Ordinal) == true);

    private static async Task WaitAsync(Func<bool> ready, CancellationToken token)
    {
        while (!ready())
        {
            await Task.Delay(50, token);
        }
    }
}
