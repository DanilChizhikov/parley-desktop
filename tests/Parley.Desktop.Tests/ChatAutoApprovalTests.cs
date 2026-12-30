using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatAutoApprovalTests
{
    [TestMethod]
    public async Task HeaderCanEnableBeforeFirstSendAndOnlyCarriesSelectedChatPreference()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DialogTests.RunAsync(() => VerifyHeaderAsync(timeout.Token), timeout.Token);
    }

    [TestMethod]
    public async Task LegacyConsentRequiresUpdatedConsentRegardlessOfStoredGlobalPolicy()
    {
        using var folder = new TemporaryDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        var store = new WorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var profile = new BackendProfile(BackendKind.Claude);
        var legacy = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow)
        {
            ChatAutoApprove = true, ChatAutoApproveRevision = Guid.NewGuid()
        };
        var previousOrdinary = legacy with { Id = Guid.NewGuid(), ChatAutoApproveAllOrdinary = true };
        var current = legacy with { Id = Guid.NewGuid(), ChatAutoApproveAllOrdinary = true, ChatAutoApproveMcp = true };
        var disabled = legacy with { Id = Guid.NewGuid(), ChatAutoApprove = false, ChatAutoApproveAllOrdinary = false };
        var project = new WorkspaceProject(folder.Path, profile) { Sessions = [legacy, previousOrdinary, current, disabled] };
        await store.UpdateAsync(state => state.Put(project), token);
        foreach (var policy in new[] { ChatAutoApprovalPolicy.ExistingRules, ChatAutoApprovalPolicy.AllowAllOrdinary })
        {
            await store.UpdateAsync(state => state with { Preferences = state.Preferences with
            {
                AutoApprovalPolicy = policy, AutoApprovalPolicyRevision = Guid.NewGuid()
            } }, token);
            var sessions = (await store.ReadAsync(token)).Find(folder.Path)!.Sessions;
            Assert.IsNull(sessions[0].ChatAutoApproveAllOrdinary);
            Assert.IsFalse(sessions[0].HasCurrentAutoApprovalConsent);
            Assert.IsTrue(sessions[0].NeedsAutoApprovalConsentUpdate);
            Assert.IsFalse(sessions[1].HasCurrentAutoApprovalConsent);
            Assert.IsTrue(sessions[1].NeedsAutoApprovalConsentUpdate);
            Assert.IsTrue(sessions[2].HasCurrentAutoApprovalConsent);
            Assert.IsFalse(sessions[2].NeedsAutoApprovalConsentUpdate);
            Assert.IsFalse(sessions[3].HasCurrentAutoApprovalConsent);
            Assert.IsFalse(sessions[3].NeedsAutoApprovalConsentUpdate);
            Assert.IsFalse(sessions[0].HasCurrentBroadAutoApproval(sessions[0]));
            Assert.IsTrue(sessions[2].HasCurrentBroadAutoApproval(sessions[2]));
        }
    }

    [TestMethod]
    public async Task LegacyToolbarConsentDismissalStaysOffAndExplicitUpdateIsPersisted()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("parley-auto-approval-legacy-");
            var window = new MainWindow(folder.FullName, preview: true) { StartScenario = PreviewScenario.Empty, Width = 1550 };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var token = timeout.Token;
                var control = window.FindControl<Button>("ChatAutoApproveButton")!;
                var label = window.FindControl<TextBlock>("ChatAutoApproveLabel")!;
                var dialog = window.FindControl<DialogHost>("Dialogs")!;
                var store = new WorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks());
                await UntilAsync(() => control.IsEffectivelyVisible && control.IsEffectivelyEnabled, token);
                var original = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
                var legacy = original with { ChatAutoApprove = true, ChatAutoApproveRevision = Guid.NewGuid() };
                // Inject the exact old serialized record into this already
                // opened isolated preview, exercising the real toolbar and
                // store without reading or changing any production profile.
                await store.UpdateAsync(state =>
                {
                    var project = state.Projects.Single();
                    return state.Put(project with { Sessions = [legacy] }) with
                    {
                        Preferences = state.Preferences with { AutoApprovalPolicy = ChatAutoApprovalPolicy.AllowAllOrdinary }
                    };
                }, token);
                var chat = (ProjectChat)typeof(MainWindow).GetProperty("Chat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                typeof(ProjectChat).GetProperty("Session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(chat, legacy);
                typeof(MainWindow).GetMethod("RenderChatAutoApproval", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [chat]);
                Assert.AreEqual(UiText.Get("ChatAutoApproveUpdateConsent"), label.Text);
                Assert.IsFalse(control.Classes.Contains("enabled"));
                Assert.IsFalse(chat.AutoApproveEnabled);

                Click(control);
                await UntilAsync(() => dialog.IsOpen, token);
                Click(FindDialogButton(dialog, "CancelAction"));
                await UntilAsync(() => !dialog.IsOpen && control.IsEffectivelyEnabled, token);
                Assert.IsFalse(chat.AutoApproveEnabled);
                Assert.AreEqual(legacy.ChatAutoApproveRevision, (await store.ReadAsync(token)).Projects.Single().Sessions.Single().ChatAutoApproveRevision);

                Click(control);
                await UntilAsync(() => dialog.IsOpen, token);
                Click(FindDialogButton(dialog, "ChatAutoApproveEnable"));
                await UntilAsync(() => control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
                var enabled = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
                Assert.IsTrue(enabled.HasCurrentAutoApprovalConsent);
                Assert.AreNotEqual(legacy.ChatAutoApproveRevision, enabled.ChatAutoApproveRevision);
                Assert.AreEqual(UiText.Get("ChatAutoApprove"), label.Text);
                return true;
            }
            finally
            {
                await ClosePreviewAsync(window, closed.Task);
            }
        }, timeout.Token);
    }

    private static async Task<bool> VerifyHeaderAsync(CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("parley-auto-approval-");
        var window = new MainWindow(folder.FullName, preview: true) { StartScenario = PreviewScenario.Empty, Width = 1550 };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        try
        {
            var control = window.FindControl<Button>("ChatAutoApproveButton")!;
            var header = window.FindControl<Grid>("ProjectHeader")!;
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            var dialog = window.FindControl<DialogHost>("Dialogs")!;
            var store = new WorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks());
            await UntilAsync(() => control.IsEffectivelyVisible && control.IsEffectivelyEnabled && pane.UseWorktree.IsVisible, token);
            var original = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsNotNull(original.DraftWorktree);
            Assert.IsFalse(original.ChatAutoApprove);
            Assert.IsFalse(control.Classes.Contains("enabled"));
            Assert.IsTrue(header.GetVisualDescendants().Contains(control));

            Click(control);
            await UntilAsync(() => dialog.IsOpen, token);
            Click(DialogButton("CancelAction"));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await UntilAsync(() => !dialog.IsOpen && control.IsEffectivelyEnabled, token);
            Assert.IsFalse((await store.ReadAsync(token)).Projects.Single().Sessions.Single().ChatAutoApprove);

            Click(control);
            await UntilAsync(() => dialog.IsOpen, token);
            Click(DialogButton("ChatAutoApproveEnable"));
            await UntilAsync(() => control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
            var enabled = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.AreEqual(original.Id, enabled.Id);
            Assert.IsTrue(enabled.ChatAutoApprove);
            Assert.AreEqual(true, enabled.ChatAutoApproveAllOrdinary);
            Assert.IsTrue(enabled.ChatAutoApproveMcp);
            Assert.AreEqual(ChatAutoApprovalPolicy.ExistingRules, (await store.ReadAsync(token)).Preferences.AutoApprovalPolicy);
            Assert.IsTrue(enabled.HasCurrentAutoApprovalConsent);
            Assert.AreNotEqual(Guid.Empty, enabled.ChatAutoApproveRevision);

            pane.PromptInput.Text = "Check the preview workspace";
            Click(pane.SendButton);
            await UntilAsync(() => !pane.UseWorktree.IsVisible && !pane.CancelTurnButton.IsVisible, token);
            var converted = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsNull(converted.DraftWorktree);
            Assert.IsTrue(converted.ChatAutoApprove);
            Assert.AreEqual(true, converted.ChatAutoApproveAllOrdinary);
            Assert.IsTrue(converted.ChatAutoApproveMcp);
            Assert.AreEqual(enabled.ChatAutoApproveRevision, converted.ChatAutoApproveRevision);
            Assert.IsTrue(control.Classes.Contains("enabled"));

            Click(control);
            await UntilAsync(() => !control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
            await UntilSavedAsync(store, converted.Id, token);
            var disabled = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsFalse(disabled.ChatAutoApprove);
            Assert.AreEqual(false, disabled.ChatAutoApproveAllOrdinary);
            Assert.IsFalse(disabled.ChatAutoApproveMcp);
            Assert.AreNotEqual(converted.ChatAutoApproveRevision, disabled.ChatAutoApproveRevision);

            Click(control);
            await UntilAsync(() => dialog.IsOpen, token);
            Click(DialogButton("ChatAutoApproveEnable"));
            await UntilAsync(() => control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
            Click(window.FindControl<Button>("NewChatButton")!);
            await UntilAsync(() => pane.UseWorktree.IsVisible && !control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
            var project = (await store.ReadAsync(token)).Projects.Single();
            Assert.HasCount(2, project.Sessions);
            Assert.IsTrue(project.Sessions.Single(session => session.Id == converted.Id).ChatAutoApprove);
            Assert.IsFalse(project.Sessions.Single(session => session.Id == project.SelectedSession).ChatAutoApprove);

            window.Width = 760;
            window.UpdateLayout();
            var point = control.TranslatePoint(default, header);
            Assert.IsNotNull(point);
            Assert.IsTrue(point.Value.X >= 0);
            Assert.IsLessThanOrEqualTo(header.Bounds.Width + 1, point.Value.X + control.Bounds.Width);
            return true;

            Button DialogButton(string resource) => FindDialogButton(dialog, resource);
        }
        finally
        {
            await ClosePreviewAsync(window, closed.Task);
        }
    }

    // DialogHost.Present attaches an actual DialogView with a concrete footer.
    // Read that attached control tree directly; the theme's visual template may
    // not yet be measured when IsOpen first becomes true.
    private static Button FindDialogButton(DialogHost host, string resource)
    {
        var layer = (Grid)host.Children[^1];
        var view = layer.Children.OfType<Border>().Select(border => border.Child).OfType<UserControl>().Single();
        var content = (Grid)view.Content!;
        var footer = content.Children.OfType<Border>().Single(border => border.Classes.Contains("dialog-footer"));
        var actions = (StackPanel)footer.Child!;
        return actions.Children.OfType<Button>().Single(button => Equals(button.Content, UiText.Get(resource)));
    }

    private static async Task ClosePreviewAsync(Window window, Task closed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var host = window.FindControl<DialogHost>("Dialogs")!;
        while (!closed.IsCompleted)
        {
            timeout.Token.ThrowIfCancellationRequested();
            while (host.IsOpen)
                host.Dismiss();
            window.Close();
            if (!closed.IsCompleted)
                await Task.WhenAny(closed, Task.Delay(25, timeout.Token));
        }
        await closed;
    }

    private static async Task UntilSavedAsync(WorkspaceStore store, Guid id, CancellationToken token)
    {
        while ((await store.ReadAsync(token)).Projects.Single().Sessions.Single(session => session.Id == id).ChatAutoApprove)
            await Task.Delay(20, token);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task UntilAsync(Func<bool> ready, CancellationToken token)
    {
        while (!ready())
            await Task.Delay(20, token);
    }
}
