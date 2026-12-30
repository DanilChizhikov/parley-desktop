using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PersonalDotInteractionTests
{
    [TestMethod]
    public async Task CompactContextStaysAboveComposerAndPreservesIndependentDrafts()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("dot-drafts-");
            var locks = new OperatingSystemSessionFileLocks();
            var store = new DotWorkspaceStore(directory.FullName, locks);
            var transport = new DotPreviewTransport();
            var service = new DotWorkspaceService(store, transport);
            var secrets = new PreviewSecretStore();
            await using var dot = new DotWorkspaceView(service, secrets, () => []);
            var window = new Window { Width = 480, Height = 456, Content = dot.Main };
            try
            {
                var state = DotPreviewFixtures.Create("dot-working");
                dot.ShowPreview(state, "Chat");
                window.Show();
                window.UpdateLayout();
                var prompt = dot.Main.GetVisualDescendants().OfType<TextBox>().Single(input => input.Classes.Contains("dot-composer-input"));
                Assert.IsTrue(prompt.Focus());
                const string draft = "one\ntwo\nthree\nfour\nfive\nsix\nseven";
                window.KeyTextInput(draft);
                var original = prompt.Text;
                Assert.IsTrue(original?.Contains("seven"));
                Click(dot.Main, "ContextHeader");
                window.UpdateLayout();
                var popup = dot.Main.GetVisualDescendants().OfType<DotContextChooser>().Single();
                Assert.AreEqual(438, popup.Bounds.Width, 1);
                var composer = dot.Main.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("dot-composer"));
                var bottom = popup.TranslatePoint(new Point(0, popup.Bounds.Height), composer);
                Assert.IsTrue(bottom is { Y: <= -7 });
                Click(dot.Main, "ApplyContext");
                window.UpdateLayout();
                Assert.IsTrue(prompt.IsFocused);
                dot.Select(state.Conversations[1].Id);
                Assert.IsTrue(string.IsNullOrEmpty(prompt.Text));
                dot.Select(state.Conversations[0].Id);
                Assert.AreEqual(original, prompt.Text);
                return true;
            }
            finally
            {
                window.Close();
                directory.Delete(true);
            }
        }, timeout.Token);
    }

    [TestMethod]
    public async Task CompactGraphSupportsZoomPanSelectionAndReset()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(() =>
        {
            var state = DotPreviewFixtures.Create("dot-working");
            var report = state.Conversations[0].LatestReport!;
            var layout = new DotGraphLayout();
            var graph = new DotGraphView();
            graph.Show(report.Tasks, layout, report.Status);
            var window = new Window { Width = 452, Height = 386, Content = graph };
            try
            {
                window.Show();
                window.UpdateLayout();
                var canvas = graph.Children.OfType<Border>().Single();
                Assert.IsTrue(canvas.Bounds.Height >= 130);
                var node = graph.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == report.Tasks[1].Title);
                var origin = node.TranslatePoint(default, window)!.Value;
                var anchor = canvas.TranslatePoint(new Point(12, 12), window)!.Value;
                var shift = new Vector(20, 10);
                window.MouseDown(anchor, MouseButton.Left);
                window.MouseMove(anchor + shift);
                window.MouseUp(anchor + shift, MouseButton.Left);
                window.UpdateLayout();
                var panned = node.TranslatePoint(default, window)!.Value;
                Assert.AreEqual(origin.X + shift.X, panned.X, 1);
                var wheel = new Vector(0, 1);
                window.MouseWheel(anchor, wheel);
                window.UpdateLayout();
                var zoomed = node.TranslatePoint(default, window)!.Value;
                Assert.IsTrue(zoomed.X > panned.X);
                Click(graph, "Fit");
                window.UpdateLayout();
                var fitted = node.TranslatePoint(default, window)!.Value;
                Assert.AreEqual(origin.X, fitted.X, 1);
                var midpoint = new Point(node.Bounds.Width / 2, node.Bounds.Height / 2);
                var center = node.TranslatePoint(midpoint, window)!.Value;
                var id = report.Tasks[1].TaskId;
                var initial = layout.Positions[id];
                window.MouseDown(center, MouseButton.Left);
                window.MouseMove(center + shift);
                window.MouseUp(center + shift, MouseButton.Left);
                Assert.IsTrue(node.Classes.Contains("selected"));
                Assert.AreNotEqual(initial, layout.Positions[id]);
                Click(graph, "Reset");
                Assert.AreEqual(initial, layout.Positions[id]);
                return Task.FromResult(true);
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    [TestMethod]
    public async Task AttachmentOnlySendBlocksCachedExampleUntilSendCompletes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            using var directory = new TemporaryDirectory();
            var store = await CreateStoreAsync(directory.Path, timeout.Token);
            var transport = new BlockingTransport();
            var service = new DotWorkspaceService(store, transport);
            var secrets = new PreviewSecretStore();
            var profile = new BackendProfile(BackendKind.None);
            var project = new WorkspaceProject(directory.Path, profile);
            await using var dot = new DotWorkspaceView(service, secrets, () => [project]);
            var window = new Window { Width = 960, Height = 720, Content = dot.Main };
            try
            {
                window.Show();
                dot.Start();
                var prompt = await WaitForPromptAsync(window, timeout.Token);
                var first = dot.Conversations[0].Id;
                var second = dot.Conversations[1].Id;
                var example = ExampleButton(dot.Main);
                Assert.IsTrue(example.IsEffectivelyEnabled);
                AttachFile(window, dot.Main);
                Click(dot.Main, "Send");
                var outgoing = await transport.Entered.Task.WaitAsync(timeout.Token);
                Assert.AreEqual(first, outgoing.ConversationId);
                Assert.AreEqual("sample.txt", outgoing.Attachments.Single().Name);
                Assert.IsFalse(prompt.IsEffectivelyEnabled);
                Assert.AreSame(example, ExampleButton(dot.Main));
                Assert.IsFalse(example.IsEffectivelyEnabled);
                var attemptedClick = new RoutedEventArgs(Button.ClickEvent);
                example.RaiseEvent(attemptedClick);
                Assert.IsTrue(string.IsNullOrEmpty(prompt.Text));

                dot.Select(second);
                window.UpdateLayout();
                var nextExample = ExampleButton(dot.Main);
                Assert.IsFalse(nextExample.IsEffectivelyEnabled);
                transport.Release.TrySetResult();
                await WaitForPromptAsync(window, timeout.Token);
                Assert.AreSame(nextExample, ExampleButton(dot.Main));
                Assert.IsTrue(nextExample.IsEffectivelyEnabled);
                var sent = dot.Conversations.Single(item => item.Id == first).Messages.Single();
                Assert.AreEqual(DotDeliveryStatus.Accepted, sent.Delivery);
                Assert.AreEqual("", sent.Text);
                Assert.AreEqual("sample.txt", sent.Attachments.Single().Name);
                Click(dot.Main, "TryExample");
                var expected = DotUi.Text("Example");
                Assert.AreEqual(expected, prompt.Text);
                dot.Select(first);
                Assert.IsTrue(string.IsNullOrEmpty(prompt.Text));
                dot.Select(second);
                Assert.AreEqual(expected, prompt.Text);
                return true;
            }
            finally
            {
                transport.Release.TrySetResult();
                window.Close();
            }
        }, timeout.Token);
    }

    [TestMethod]
    public async Task CompactTitleDetailsDismissesContextBeforeEscapeAndReturnToChat()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("dot-title-");
            await CreateStoreAsync(directory.FullName, timeout.Token);
            var window = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty", Width = 760, Height = 520 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Click(window, "PersonalDot");
                var prompt = await WaitForPromptAsync(window, timeout.Token);
                var normalHeight = prompt.MaxHeight;
                var title = window.FindControl<ContentControl>("DotTitleHost")!;
                var details = title.GetVisualDescendants().OfType<Button>().Single();
                var main = window.FindControl<ContentControl>("DotViewHost")!;
                bool? escapeHandled = null;
                window.AddHandler(InputElement.KeyDownEvent, (_, args) =>
                {
                    if (args.Key == Key.Escape)
                        escapeHandled = args.Handled;
                }, RoutingStrategies.Bubble, handledEventsToo: true);

                var header = main.GetVisualDescendants().OfType<Button>().Single(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == DotUi.Text("ContextHeader"));
                ClickTitle(window, header);
                window.UpdateLayout();
                Assert.IsTrue(prompt.MaxHeight < normalHeight);
                Assert.IsTrue(main.GetVisualDescendants().OfType<DotContextChooser>().Single().IsEffectivelyVisible);
                ClickTitle(window, details);
                Assert.IsFalse(prompt.IsEffectivelyVisible);
                Assert.AreEqual(normalHeight, prompt.MaxHeight);
                Assert.IsFalse(main.GetVisualDescendants().OfType<DotContextChooser>().Any());
                escapeHandled = null;
                Escape(window);
                Assert.AreEqual(false, escapeHandled);
                ClickTitle(window, details);
                Assert.IsTrue(prompt.IsEffectivelyVisible);
                Assert.IsFalse(main.GetVisualDescendants().OfType<DotContextChooser>().Any());

                ClickTitle(window, header);
                Assert.IsTrue(prompt.MaxHeight < normalHeight);
                Assert.IsTrue(main.GetVisualDescendants().OfType<DotContextChooser>().Single().IsEffectivelyVisible);
                Assert.IsTrue(header.Focus());
                escapeHandled = null;
                Escape(window);
                Assert.AreEqual(true, escapeHandled);
                Assert.AreEqual(normalHeight, prompt.MaxHeight);
                Assert.IsFalse(main.GetVisualDescendants().OfType<DotContextChooser>().Any());
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    private static async Task<DotWorkspaceStore> CreateStoreAsync(string directory, CancellationToken token)
    {
        var locks = new OperatingSystemSessionFileLocks();
        var store = new DotWorkspaceStore(directory, locks);
        var settings = new DotConnectionSettings
        {
            Sender = "owner@example.test", UserName = "owner@example.test", Recipient = "dot@example.test",
            SmtpHost = "smtp.example.test", ImapHost = "imap.example.test", CredentialReference = "synthetic-ref", Enabled = true
        };
        var first = new DotConversation { Id = Guid.NewGuid(), UpdatedAt = DateTimeOffset.UtcNow };
        var second = new DotConversation { Id = Guid.NewGuid(), Title = "Second" };
        await store.UpdateAsync(state => state with
        {
            Settings = settings, ConnectionVerified = true, ConnectionRevision = Guid.NewGuid(), Conversations = [first, second]
        }, token);
        return store;
    }

    private static async Task<TextBox> WaitForPromptAsync(Window window, CancellationToken token)
    {
        while (true)
        {
            window.UpdateLayout();
            var prompt = window.GetVisualDescendants().OfType<TextBox>().SingleOrDefault(input => input.Classes.Contains("dot-composer-input"));
            if (prompt is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
                return prompt;
            await Task.Delay(10, token);
        }
    }

    private static Button ExampleButton(Control root)
    {
        var name = DotUi.Text("TryExample");
        return root.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_selected")]
    private static extern ref List<DotAttachment> SelectedFiles(DotContextChooser chooser);

    private static void AttachFile(Window window, Control main)
    {
        Click(main, "ContextHeader");
        window.UpdateLayout();
        var chooser = main.GetVisualDescendants().OfType<DotContextChooser>().Single();
        var scopes = chooser.GetVisualDescendants().OfType<RadioButton>().ToArray();
        var brief = DotUi.Text("ProjectBrief");
        var files = DotUi.Text("SelectedFiles");
        scopes.Single(option => AutomationProperties.GetName(option) == brief).IsChecked = true;
        window.UpdateLayout();
        var project = chooser.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("dot-project"));
        var click = new RoutedEventArgs(Button.ClickEvent);
        project.RaiseEvent(click);
        var attachment = new DotAttachment { Name = "sample.txt", Bytes = [1, 2, 3] };
        SelectedFiles(chooser).Add(attachment);
        scopes.Single(option => AutomationProperties.GetName(option) == files).IsChecked = true;
        window.UpdateLayout();
        Click(chooser, "ApplyContext");
        window.UpdateLayout();
    }

    private static void ClickTitle(Window window, Button details)
    {
        var center = new Point(details.Bounds.Width / 2, details.Bounds.Height / 2);
        var point = details.TranslatePoint(center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }

    private static void Escape(Window window)
    {
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.UpdateLayout();
    }

    private static void Click(Control root, string key)
    {
        var name = DotUi.Text(key);
        var button = root.GetVisualDescendants().OfType<Button>().Single(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == name);
        Assert.IsTrue(button.IsEffectivelyEnabled);
        var click = new RoutedEventArgs(Button.ClickEvent);
        button.RaiseEvent(click);
    }

    private sealed class BlockingTransport : IDotMailTransport
    {
        internal TaskCompletionSource<DotOutgoingMail> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<DotSendResult> SendAsync(DotOutgoingMail mail, CancellationToken token)
        {
            Entered.TrySetResult(mail);
            await Release.Task.WaitAsync(token);
            return new DotSendResult(DotDeliveryStatus.Accepted);
        }

        public Task<DotPollResult> PollAsync(DotPollRequest request, CancellationToken token) => Task.FromResult(new DotPollResult());
        public Task<DotConnectionResult> TestAsync(DotConnectionSettings settings, CancellationToken token) => throw new NotSupportedException();
        public Task<DotSendResult> ReconcileAsync(DotReconcileRequest request, CancellationToken token) => throw new NotSupportedException();
    }
}
