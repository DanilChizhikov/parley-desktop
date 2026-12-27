using Avalonia.Threading;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private async Task ShowContextHandoffAsync(ProjectChat source, ChatLine? through = null, Guid? parent = null)
    {
        var project = _workspace.Find(source.Root);
        var messages = source.Transcript.HandoffMessages(through, responseOnly: parent.HasValue);
        if (project is null || messages.Length == 0)
        {
            WorkspaceError.Text = UiText.Get("HandoffNoMessages");
            WorkspaceError.IsVisible = true;
            return;
        }

        var targets = project.Sessions.Where(session => session.IsOpen && session.Id != source.Session.Id &&
            (!parent.HasValue || session.Id == parent.Value)).ToArray();
        if (parent.HasValue && targets.Length == 0)
        {
            WorkspaceError.Text = UiText.Get("HandoffParentClosed");
            WorkspaceError.IsVisible = true;
            return;
        }

        var activeProfile = source.Session.NextProfile ?? source.Session.Profile;
        var profiles = _workspace.ProfilesFor(project).Where(item => !item.SameAccount(activeProfile)).Prepend(activeProfile).ToArray();
        var dialog = new ContextHandoffDialog((messages, targets, profiles), (parent.HasValue, Unavailable),
            (snapshot, profile, token) => _backend.SummarizeAsync((profile, source.WorkingDirectory, snapshot), token));
        var choice = await dialog.ShowDialog(this);
        if (choice is null || !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        if (choice.Target is { } id)
        {
            var target = targets.First(session => session.Id == id);
            await OpenSelectedChatAsync((source.Root, target, source.Configuration), _lifetime.Token);
            var chat = _chats.Find(id);
            if (chat is null)
            {
                return;
            }

            if (LeadState(chat)?.Enabled == true)
            {
                WorkspaceError.Text = "Stop Lead Agent before preparing context for this chat.";
                WorkspaceError.IsVisible = true;
                return;
            }
            await chat.SetPendingContextAsync(choice.Snapshot, _lifetime.Token);
            await SelectSessionAsync(source.Root, id);
        }
        else
        {
            await HandoffToNewChatAsync(source, choice.Profile, choice.Snapshot);
            return;
        }

        await _selectionLoad;
        Dispatcher.UIThread.Post(() => PromptInput.Focus());
        ShowContextPrepared();

        bool Unavailable(Guid id) => _chats.Find(id) is { } chat && (chat.IsRunning || !chat.CanSend || LeadState(chat)?.Enabled == true);
    }

    private async Task HandoffRecentAsync(ProjectChat source, BackendProfile profile, int count)
    {
        var messages = source.Transcript.HandoffMessages(null, responseOnly: false);
        if (messages.Length == 0)
        {
            WorkspaceError.Text = UiText.Get("HandoffNoMessages");
            WorkspaceError.IsVisible = true;
            return;
        }

        var snapshot = string.Join("\n\n", messages.TakeLast(count));
        await HandoffToNewChatAsync(source, profile, snapshot);
    }

    private async Task HandoffToNewChatAsync(ProjectChat source, BackendProfile profile, string snapshot)
    {
        if (!await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var persistence = new ChatPersistence(source.Root, _locks, _worktrees);
        var isolation = (source.Configuration.Skills, UseWorktree: false, ScopedLease: true);
        var saved = await persistence.CreateAsync(profile, _lifetime.Token, isolation);
        saved = saved with { PendingContext = snapshot, ParentChat = source.Session.Id, Options = source.Session.Options };
        await UpdateProjectAsync(source.Root, current => current with
        {
            Sessions = [.. current.Sessions, saved], SelectedSession = saved.Id
        });
        RestoreSelectedChat();
        ProjectPane.SelectedItem = ChatTab;
        await _selectionLoad;
        Dispatcher.UIThread.Post(() => PromptInput.Focus());
        ShowContextPrepared();
    }

    private void ShowContextPrepared()
    {
        var toast = new Shell.Toast(Shell.ToastLevel.Info, UiText.Get("ToastContextPrepared"));
        ShowToast(toast);
    }
}
