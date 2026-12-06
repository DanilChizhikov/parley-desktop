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
        var choice = await dialog.ShowDialog<ContextHandoffChoice?>(this);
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

            await chat.SetPendingContextAsync(choice.Snapshot, _lifetime.Token);
            await SelectSessionAsync(source.Root, id);
        }
        else
        {
            var persistence = new ChatPersistence(source.Root, _locks, _previewDirectory is null ? _worktrees : null);
            var isolation = (source.Configuration.Skills, !_workspace.Preferences.UseWorktrees, true);
            var saved = await persistence.CreateAsync(choice.Profile, _lifetime.Token, isolation);
            saved = saved with { PendingContext = choice.Snapshot, ParentChat = source.Session.Id, Options = source.Session.Options };
            await UpdateProjectAsync(source.Root, current => current with
            {
                Sessions = [.. current.Sessions, saved], SelectedSession = saved.Id
            });
            RestoreSelectedChat();
            ProjectPane.SelectedItem = ChatTab;
        }

        await _selectionLoad;
        Dispatcher.UIThread.Post(() => PromptInput.Focus());

        bool Unavailable(Guid id) => _chats.Find(id) is { } chat && (chat.IsRunning || !chat.CanSend);
    }
}
