using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class AgentGraphScreenTests
{
    [TestMethod]
    public async Task ViewportDividerAndPlaceholderStayAlignedWhileResizingAndSelectingNodes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyScreenAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyScreenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var graph = new AgentGraphScreen();
        var window = new Window { Width = 850, Height = 560, Content = graph };
        graph.Show(UiText.Get("NoChatOpen"), [], new TranscriptContext(null));
        window.Show();
        try
        {
            window.UpdateLayout();
            var panel = Details(graph);
            var canvas = graph.GetVisualDescendants().OfType<AgentGraphCanvas>().Single();
            var splitter = Splitter(graph);
            var empty = graph.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Text == UiText.Get("EmptyDetails"));
            Assert.AreEqual(new CornerRadius(0), canvas.CornerRadius);
            Assert.AreEqual(new Thickness(0), canvas.BorderThickness);
            Assert.IsTrue(canvas.ClipToBounds);
            Assert.AreEqual(280, panel.Bounds.Width, 1);
            AssertCentered(empty, panel);
            AssertDivider(graph, canvas, splitter, panel);

            double? saved = null;
            var changes = 0;
            graph.DetailsWidthChanged += value => { saved = value; changes++; };
            Drag(window, splitter, 0);
            Assert.AreEqual(0, changes, "No-op click must keep the automatic width preference.");
            await Task.Delay(600, token);
            Drag(window, splitter, -100);
            Assert.AreEqual(380, panel.Bounds.Width, 2);
            Drag(window, splitter, 45);
            Assert.AreEqual(335, panel.Bounds.Width, 2);
            Assert.AreEqual(panel.Bounds.Width, saved!.Value, 2);
            Assert.AreEqual(2, changes);
            AssertCentered(empty, panel);

            window.Width = 450;
            await Task.Yield();
            await Task.Delay(50, token);
            window.UpdateLayout();
            Assert.AreEqual(450, graph.Bounds.Width, 2);
            Assert.IsTrue(panel.Bounds.Width <= 201, $"Narrow panel={panel.Bounds.Width}, graph={graph.Bounds.Width}, canvas={canvas.Bounds.Width}");
            Assert.IsTrue(canvas.Bounds.Width >= 240);
            Assert.AreEqual(2, changes, "Temporary narrow bounds must not replace the preferred width.");
            var clamped = panel.Bounds.Width;
            Drag(window, splitter, 0);
            Assert.AreEqual(clamped, panel.Bounds.Width, 1);
            Assert.AreEqual(2, changes, "A click without movement must not save the temporary clamp.");
            Assert.IsTrue(splitter.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            window.UpdateLayout();
            Assert.AreEqual(clamped, panel.Bounds.Width, 1);
            Assert.AreEqual(2, changes, "An arrow blocked by the resize limit must not save the temporary clamp.");
            AssertCentered(empty, panel);
            AssertDivider(graph, canvas, splitter, panel);

            window.Width = 1220;
            await Task.Yield();
            await Task.Delay(50, token);
            window.UpdateLayout();
            Assert.AreEqual(1220, graph.Bounds.Width, 2);
            Assert.AreEqual(335, panel.Bounds.Width, 2);
            Drag(window, splitter, -600);
            Assert.AreEqual(560, panel.Bounds.Width, 2);
            Drag(window, splitter, 520);
            Assert.AreEqual(180, panel.Bounds.Width, 2);
            AssertCentered(empty, panel);
            AssertDivider(graph, canvas, splitter, panel);

            graph.SetPreferredDetailsWidth(350);
            window.UpdateLayout();
            Assert.AreEqual(350, panel.Bounds.Width, 2);
            graph.Show("Fixture", [new AgentNode("fixture", null, "Selected fixture agent")], new TranscriptContext(null));
            window.UpdateLayout();
            Assert.IsFalse(empty.IsEffectivelyVisible);
            Assert.IsTrue(panel.GetVisualDescendants().OfType<SelectableTextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == "Selected fixture agent"));
            Assert.AreEqual("fixture", canvas.Selected);
            graph.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, UiText.Get("ListMode")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsFalse(canvas.IsEffectivelyVisible);
            Assert.AreEqual(350, panel.Bounds.Width, 2);
            Assert.IsFalse(empty.IsEffectivelyVisible);
            graph.Show(UiText.Get("NoChatOpen"), [], new TranscriptContext(null));
            window.UpdateLayout();
            Assert.IsTrue(empty.IsEffectivelyVisible);
            AssertCentered(empty, panel);
            return true;
        }
        finally
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [TestMethod]
    public async Task MainWindowAgentsSplitterSavesGraphWidthIndependentlyOfChatDetails()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var token = timeout.Token;
            var folder = Directory.CreateTempSubdirectory("parley-agent-graph-width-");
            var window = new MainWindow(folder.FullName, preview: true) { StartScreen = "empty", Width = 1350, Height = 740 };
            window.Show();
            try
            {
                var agents = window.FindControl<Button>("AgentsRailButton")!;
                var workspace = window.FindControl<Button>("WorkspaceRailButton")!;
                var host = window.FindControl<ContentControl>("AgentGraphHost")!;
                agents.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                while (!host.IsEffectivelyVisible || host.Content is not AgentGraphScreen)
                    await Task.Delay(10, token);
                var graph = (AgentGraphScreen)host.Content!;
                var panel = Details(graph);
                var splitter = Splitter(graph);
                var empty = graph.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Text == UiText.Get("EmptyDetails"));
                AssertCentered(empty, panel);
                var store = new WorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks());
                await store.UpdateAsync(state => state with { Preferences = state.Preferences with { SidePanelWidth = 401 } }, token);
                var initial = panel.Bounds.Width;
                Drag(window, splitter, -91);
                var resized = panel.Bounds.Width;
                Assert.AreEqual(initial + 91, resized, 2);
                WorkspaceState state;
                do { state = await store.ReadAsync(token); if (Math.Abs(state.Preferences.AgentGraphDetailsWidth - resized) > 2) await Task.Delay(10, token); }
                while (Math.Abs(state.Preferences.AgentGraphDetailsWidth - resized) > 2);
                Assert.AreEqual(401, state.Preferences.SidePanelWidth);
                workspace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.IsFalse(host.IsVisible);
                agents.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.AreEqual(resized, panel.Bounds.Width, 2);
                AssertCentered(empty, panel);

                var workspaceFile = Path.Combine(folder.FullName, "workspace.json");
                var previous = await File.ReadAllTextAsync(workspaceFile, token);
                await File.WriteAllTextAsync(workspaceFile, "null", token);
                try
                {
                    Drag(window, splitter, 20);
                    while (!window.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == UiText.Get("WorkspaceFailure")))
                        await Task.Delay(10, token);
                }
                finally { await File.WriteAllTextAsync(workspaceFile, previous, token); }
                Drag(window, splitter, -35);
                var afterFailure = panel.Bounds.Width;
                do { state = await store.ReadAsync(token); if (Math.Abs(state.Preferences.AgentGraphDetailsWidth - afterFailure) > 2) await Task.Delay(10, token); }
                while (Math.Abs(state.Preferences.AgentGraphDetailsWidth - afterFailure) > 2);
                Assert.AreEqual(401, state.Preferences.SidePanelWidth);
                return true;
            }
            finally
            {
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }, timeout.Token);
    }

    private static Border Details(AgentGraphScreen graph) => graph.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("graph-details"));
    private static GridSplitter Splitter(AgentGraphScreen graph) => graph.GetVisualDescendants().OfType<GridSplitter>().Single(item => AutomationProperties.GetName(item) == UiText.Get("ResizeAgentDetails"));

    private static void AssertCentered(TextBlock placeholder, Border panel)
    {
        Assert.IsTrue(placeholder.IsEffectivelyVisible);
        var center = placeholder.TranslatePoint(new Point(placeholder.Bounds.Width / 2, placeholder.Bounds.Height / 2), panel)!.Value;
        Assert.AreEqual(panel.Bounds.Width / 2, center.X, 2);
        Assert.AreEqual(panel.Bounds.Height / 2, center.Y, 2);
    }

    private static void AssertDivider(AgentGraphScreen graph, AgentGraphCanvas canvas, GridSplitter splitter, Border panel)
    {
        var left = canvas.TranslatePoint(new Point(canvas.Bounds.Width, 0), graph)!.Value.X;
        var handle = splitter.TranslatePoint(default, graph)!.Value.X;
        var right = panel.TranslatePoint(default, graph)!.Value.X;
        Assert.AreEqual(left, handle, 1);
        Assert.AreEqual(handle + splitter.Bounds.Width, right, 1);
    }

    private static void Drag(Window window, GridSplitter splitter, double delta)
    {
        var start = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, 60), window)!.Value;
        var end = new Point(start.X + delta, start.Y);
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        window.UpdateLayout();
    }
}
