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
    public async Task SettingsRequireExplicitConfirmationBeforeBroadPolicyIsSaved()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("parley-auto-policy-");
            var window = new MainWindow(folder.FullName, preview: true)
                { StartScenario = PreviewScenario.Empty, StartSettings = SettingsCategory.Project };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var dialogs = window.FindControl<DialogHost>("Dialogs")!;
                var store = new WorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks());
                PreferencesEditor? editor = null;
                await UntilAsync(() => (editor = window.GetVisualDescendants().OfType<PreferencesEditor>().FirstOrDefault()) is not null, timeout.Token);
                var picker = editor!.FindControl<ComboBox>("AutoApprovalPolicyPicker")!;
                var save = editor!.FindControl<Button>("SaveButton")!;
                Assert.AreEqual(0, picker.SelectedIndex);
                picker.SelectedIndex = 1;
                Click(save);
                await UntilAsync(() => dialogs.IsOpen, timeout.Token);
                Click(DialogButton("CancelAction"));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                await UntilAsync(() => !dialogs.IsOpen && save.IsEffectivelyEnabled, timeout.Token);
                Assert.AreEqual(ChatAutoApprovalPolicy.ExistingRules, (await store.ReadAsync(timeout.Token)).Preferences.AutoApprovalPolicy);

                Click(save);
                await UntilAsync(() => dialogs.IsOpen, timeout.Token);
                Click(DialogButton("ChatAutoApprovalAllowAllConfirm"));
                while ((await store.ReadAsync(timeout.Token)).Preferences.AutoApprovalPolicy != ChatAutoApprovalPolicy.AllowAllOrdinary)
                    await Task.Delay(20, timeout.Token);
                var broad = (await store.ReadAsync(timeout.Token)).Preferences;
                Assert.AreNotEqual(Guid.Empty, broad.AutoApprovalPolicyRevision);
                await UntilAsync(() => !dialogs.IsOpen && save.IsEffectivelyEnabled, timeout.Token);
                picker.SelectedIndex = 0;
                Click(save);
                while ((await store.ReadAsync(timeout.Token)).Preferences.AutoApprovalPolicy != ChatAutoApprovalPolicy.ExistingRules)
                    await Task.Delay(20, timeout.Token);
                var restricted = (await store.ReadAsync(timeout.Token)).Preferences;
                Assert.AreNotEqual(broad.AutoApprovalPolicyRevision, restricted.AutoApprovalPolicyRevision);
                Assert.IsFalse(dialogs.IsOpen);
                return true;

                Button DialogButton(string resource) => FindDialogButton(dialogs, resource);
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
            Assert.AreNotEqual(Guid.Empty, enabled.ChatAutoApproveRevision);

            pane.PromptInput.Text = "Check the preview workspace";
            Click(pane.SendButton);
            await UntilAsync(() => !pane.UseWorktree.IsVisible && !pane.CancelTurnButton.IsVisible, token);
            var converted = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsNull(converted.DraftWorktree);
            Assert.IsTrue(converted.ChatAutoApprove);
            Assert.AreEqual(enabled.ChatAutoApproveRevision, converted.ChatAutoApproveRevision);
            Assert.IsTrue(control.Classes.Contains("enabled"));

            Click(control);
            await UntilAsync(() => !control.Classes.Contains("enabled") && control.IsEffectivelyEnabled, token);
            await UntilSavedAsync(store, converted.Id, token);
            var disabled = (await store.ReadAsync(token)).Projects.Single().Sessions.Single();
            Assert.IsFalse(disabled.ChatAutoApprove);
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
