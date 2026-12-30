using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private void RenderChatAutoApproval(ProjectChat? chat)
    {
        var enabled = chat?.AutoApproveEnabled == true;
        var writable = chat?.CanSetAutoApproval == true;
        var mode = chat?.IsRunning == true ? chat.Session.Mode : ComposerMode;
        var paused = mode is not (PermissionMode.Manual or PermissionMode.AcceptEdits) || chat?.AutoApprovalExecutionPaused == true;
        ChatAutoApproveButton.IsVisible = chat is not null;
        ChatAutoApproveButton.IsEnabled = writable && !_busyVisible;
        ChatAutoApproveButton.Classes.Set("enabled", enabled);
        ChatAutoApproveTrack.Classes.Set("enabled", enabled);
        ChatAutoApproveThumb.Classes.Set("enabled", enabled);
        ChatAutoApproveThumb.HorizontalAlignment = enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var legacyRules = chat?.Session.ChatAutoApprove == true && !enabled && chat.AutoApprovalRevocationPending == false;
        ChatAutoApproveLabel.Text = UiText.Get(legacyRules ? "ChatAutoApproveRulesOnly" : "ChatAutoApprove");
        var status = !writable ? "ChatAutoApproveUnavailable"
            : chat?.AutoApprovalRevocationPending == true ? "ChatAutoApproveSaveFailed"
            : enabled ? paused ? "ChatAutoApprovePaused" : "ChatAutoApproveOnAll"
            : legacyRules ? "ChatAutoApproveOn" : "ChatAutoApproveOff";
        LineIcon.Label(ChatAutoApproveButton, UiText.Get(status));
        UpdateCardHeaderDensity();
    }

    private async Task ToggleChatAutoApprovalAsync()
    {
        if (Chat is not { CanSetAutoApproval: true } chat)
            return;

        var expected = chat.Session;
        var enable = !chat.AutoApprovalRevocationPending && !chat.AutoApproveEnabled;
        var expectedPolicy = _workspace.Preferences;
        if (enable)
        {
            if (!await ConfirmChatAutoApprovalAsync(chat) ||
                !ReferenceEquals(chat, Chat) || !chat.CanSetAutoApproval ||
                chat.Session.Id != expected.Id || chat.Session.ChatAutoApproveRevision != expected.ChatAutoApproveRevision ||
                _workspace.Preferences.AutoApprovalPolicyRevision != expectedPolicy.AutoApprovalPolicyRevision)
                return;
        }
        else
        {
            // Revoke in this process before yielding to workspace storage.
            chat.SuspendAutoApproval();
        }

        var revision = Guid.NewGuid();
        try
        {
            var updated = await _store.UpdateCheckedAsync(state =>
            {
                if (enable && state.Preferences.AutoApprovalPolicyRevision != expectedPolicy.AutoApprovalPolicyRevision)
                    throw ChatOwnershipLost();
                var project = state.Find(chat.Root) ?? throw ChatOwnershipLost();
                var saved = project.Sessions.FirstOrDefault(session => session.Id == expected.Id);
                if (saved is null || !saved.IsOpen || saved.ActiveRuntime != chat.Session.ActiveRuntime ||
                    saved.ChatAutoApprove != expected.ChatAutoApprove ||
                    saved.ChatAutoApproveAllOrdinary != expected.ChatAutoApproveAllOrdinary ||
                    saved.ChatAutoApproveRevision != expected.ChatAutoApproveRevision ||
                    !chat.CanSetAutoApproval)
                    throw ChatOwnershipLost();
                var sessions = project.Sessions.Select(session => session.Id == expected.Id
                    ? session with { ChatAutoApprove = enable, ChatAutoApproveAllOrdinary = enable, ChatAutoApproveRevision = revision } : session).ToArray();
                return state.Put(project with { Sessions = sessions });
            }, chat.EnsureWritableAsync, _lifetime.Token);
            _workspace = updated with { SelectedProject = _workspace.SelectedProject };
            chat.ApplyAutoApproval(expected, enable, revision);
        }
        catch (Exception error) when (!enable && !_closing && error is IOException or UnauthorizedAccessException or AgentBackendException or InvalidOperationException)
        {
            WorkspaceError.Text = UiText.Get("ChatAutoApproveSaveFailed");
            WorkspaceError.IsVisible = true;
        }
    }

    private Task<bool> ConfirmChatAutoApprovalAsync(ProjectChat chat)
    {
        var dialog = new DialogView<bool>
        {
            Title = UiText.Get("ChatAutoApproveTitle"),
            MaxWidth = 460
        };
        var title = Typography.Text(chat.Session.Title ?? UiText.Get("NewChat"), "label");
        title.TextWrapping = TextWrapping.Wrap;
        var scope = Typography.Text(chat.Root, "path muted");
        scope.TextWrapping = TextWrapping.Wrap;
        var identity = new Border
        {
            Padding = new Thickness(10), CornerRadius = new CornerRadius(8),
            Child = new StackPanel { Spacing = 4, Children = { title, scope } },
        };
        identity.Classes.Add("boxed");
        var content = new StackPanel { Spacing = 12, Children = { identity } };
        content.Children.Add(ApprovalPolicyRow("ChatAutoApproveOrdinary", "ChatAutoApproveOrdinaryAllBody", IconGeometry.Check));
        content.Children.Add(ApprovalPolicyRow("ChatAutoApproveBoundaries", "ChatAutoApproveBoundariesBody", IconGeometry.ShieldCheck));
        content.Children.Add(ApprovalPolicyRow("ChatAutoApproveScope", "ChatAutoApproveScopeBody", IconGeometry.Chat));
        var cancel = new Button { Content = UiText.Get("CancelAction") };
        cancel.Classes.Add("quiet");
        var enable = new Button { Content = UiText.Get("ChatAutoApproveEnable") };
        enable.Classes.Add("primary");
        cancel.Click += (_, _) => dialog.Close(false);
        enable.Click += (_, _) => dialog.Close(true);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, enable }
        };
        dialog.SetLayout(content, actions, (IconGeometry.ShieldCheck, UiText.Get("ChatAutoApproveSubtitle"), "working"));
        return dialog.ShowDialog(this);
    }

    private static Control ApprovalPolicyRow(string title, string description, Geometry icon)
    {
        var heading = Typography.Text(UiText.Get(title), "label");
        heading.TextWrapping = TextWrapping.Wrap;
        var body = Typography.Text(UiText.Get(description), "muted small");
        body.TextWrapping = TextWrapping.Wrap;
        var labels = new StackPanel { Spacing = 3, Children = { heading, body } };
        var glyph = new LineIcon { Data = icon, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9 };
        row.Children.Add(glyph);
        row.Children.Add(labels);
        Grid.SetColumn(labels, 1);
        return row;
    }
}
