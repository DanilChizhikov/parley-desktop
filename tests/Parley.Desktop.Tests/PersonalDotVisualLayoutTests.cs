using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.Settings;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PersonalDotVisualLayoutTests
{
    [TestMethod]
    public async Task ChatStartsWithCenteredTranscriptAndPersistentRelayThenAllowsCompactActivity()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            await VerifyLayoutAsync(1020);
            await VerifyLayoutAsync(475);
            return true;
        }, timeout.Token);
    }

    private static async Task VerifyLayoutAsync(int width)
    {
        var directory = Directory.CreateTempSubdirectory("dot-layout-fixture-");
        var service = new DotWorkspaceService(new DotWorkspaceStore(directory.FullName, new OperatingSystemSessionFileLocks()), new DotPreviewTransport());
        await using var dot = new DotWorkspaceView(service, new PreviewSecretStore(), () => []);
        var window = new Window { Width = width, Height = 720, Content = dot.Main };
        var compact = width < 800;
        try
        {
            var state = DotPreviewFixtures.Create("dot-working");
            dot.ShowPreview(state, "Chat");
            window.Show();
            window.UpdateLayout();
            Assert.AreEqual(width, window.Bounds.Width, 2);
            Button FindButton(string key) => dot.Main.GetVisualDescendants().OfType<Button>().First(item => AutomationProperties.GetName(item) == DotUi.Text(key));
            var composer = dot.Main.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("dot-composer"));
            Assert.IsTrue(compact ? composer.Bounds.Width < width : composer.Bounds.Width > 700 && composer.Bounds.Width <= 736);
            Assert.AreEqual(new CornerRadius(16), composer.CornerRadius);
            Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == DotUi.Text("RelayConnected")));
            Assert.IsFalse(FindButton("Activity").Classes.Contains("selected"));
            Assert.IsFalse(dot.Main.GetVisualDescendants().OfType<Button>().Any(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == DotUi.Text("Rename")));
            FindButton("Activity").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsTrue(FindButton("Activity").Classes.Contains("selected"));
            Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<Button>().Any(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == DotUi.Text("Rename")));
            Assert.AreEqual(!compact, composer.IsEffectivelyVisible);
            FindButton("Activity").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsTrue(composer.IsEffectivelyVisible);
            if (!compact)
            {
                FindButton("ContextHeader").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var chooser = dot.Main.GetVisualDescendants().OfType<DotContextChooser>().Single(item => item.IsEffectivelyVisible);
                Assert.IsTrue(chooser.Bounds.Width <= 438);
                var radios = chooser.GetVisualDescendants().OfType<RadioButton>().ToArray();
                Assert.HasCount(3, radios);
                Assert.IsTrue(radios.All(radio => radio.FlowDirection == FlowDirection.RightToLeft));
                FindButton("CloseContext").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.IsFalse(dot.Main.GetVisualDescendants().Any(item => item is DotContextChooser { IsEffectivelyVisible: true }));
            }
            FindButton("Tasks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsFalse(FindButton("ContextHeader").IsEffectivelyVisible);
            Assert.IsFalse(FindButton("ContextHeader").IsEnabled);
            var metrics = dot.Main.GetVisualDescendants().OfType<UniformGrid>().Single();
            Assert.AreEqual(compact ? 2 : 4, metrics.Columns);
            Assert.AreEqual("working", DotTaskProjection.Tone("running"));
            Assert.AreEqual("working", DotStatusPresentation.Tone("Working"));
            var tasks = dot.Main.GetVisualDescendants().OfType<DotTasksPane>().Single();
            var report = state.Conversations[0].LatestReport!;
            tasks.Show(report);
            tasks.Show(null);
            tasks.Show(report);
            window.UpdateLayout();
            Assert.IsTrue(tasks.GetVisualDescendants().OfType<Button>().Any(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == "Review layout and spacing"));
            FindButton("Graph").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsFalse(FindButton("ContextHeader").IsEffectivelyVisible);
            Assert.IsFalse(FindButton("ContextHeader").IsEnabled);
            var graph = dot.Main.GetVisualDescendants().OfType<DotGraphView>().Single();
            var canvas = graph.GetVisualDescendants().OfType<Border>().First(item => item.Classes.Contains("agent-canvas"));
            Assert.IsTrue(canvas.IsEffectivelyVisible);
            graph.Show([], new DotGraphLayout());
            window.UpdateLayout();
            Assert.IsFalse(canvas.IsEffectivelyVisible);
            Assert.IsFalse(FindButton("ZoomIn").IsEffectivelyVisible);
            Assert.IsTrue(graph.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == DotUi.Text("NoGraphTitle")));
            graph.Show(report.Tasks, new DotGraphLayout(), report.Status);
            window.UpdateLayout();
            Assert.IsTrue(canvas.IsEffectivelyVisible);
            Assert.IsTrue(FindButton("ZoomIn").IsEffectivelyVisible);

            var disconnected = new DotWorkspaceState { Conversations = [new DotConversation { Id = Guid.NewGuid(), Title = "Empty disconnected chat" }] };
            dot.ShowPreview(disconnected, "Chat");
            window.UpdateLayout();
            var context = FindButton("ContextHeader");
            Assert.IsFalse(context.IsEffectivelyVisible);
            Assert.IsFalse(context.IsEnabled);
        }
        finally
        {
            window.Close();
            directory.Delete(true);
        }
    }
}
