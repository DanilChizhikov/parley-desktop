using Avalonia.Platform.Storage;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private async Task ShowHistoryAsync()
    {
        while (_workspace.Projects.Count > 0)
        {
            var dialog = new ChatHistoryDialog(_workspace.Projects);
            var choice = await dialog.ShowDialog(this);
            if (choice is null || _workspace.Find(choice.Value.Root) is not { } project)
            {
                return;
            }

            if (choice.Value.Session is not { } id)
            {
                var path = Path.Combine(project.Root, ".parley", "sessions");
                var regular = RegularPath.Check(path, directory: true);
                var folder = new DirectoryInfo(regular);
                if (!await Launcher.LaunchDirectoryInfoAsync(folder))
                {
                    throw new IOException("Could not open the history folder.");
                }

                return;
            }

            if (!choice.Value.Delete)
            {
                await SelectSessionAsync(project.Root, id);
                return;
            }

            if (project.Sessions.FirstOrDefault(session => session.Id == id) is { } saved &&
                !await DeleteHistoryAsync(project, saved))
            {
                return;
            }
        }
    }

    private async Task DeleteSessionAsync(string root, Guid id)
    {
        if (_workspace.Find(root) is not { } project ||
            project.Sessions.FirstOrDefault(session => session.Id == id) is not { } saved)
        {
            return;
        }

        await DeleteHistoryAsync(project, saved);
    }

    private async Task<bool> DeleteHistoryAsync(WorkspaceProject project, SavedSession saved)
    {
        var id = saved.Id;
        var title = UiText.Get("DeleteChat");
        var label = CommandPaletteIndex.SessionLabel(saved);
        var text = UiText.Format("DeleteChatConfirm", label);
        var confirmed = await ChoiceDialog.ShowDangerAsync(this, (title, text), title, UiText.Get("CancelAction"));
        var active = WorkspacePaths.Equal(Project?.Root, project.Root) && project.SelectedSession == id;
        if (confirmed != 0 || active && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return false;
        }

        if (LeadActive(id))
        {
            ReportHistoryInUse();
            return false;
        }

        var open = _chats.Find(id);
        if (open is { IsRunning: true } or { PreventRetirement: true } or { IsWritable: false })
        {
            ReportHistoryInUse();
            return false;
        }

        if (_chats.Remove(id) is { } retired)
        {
            await RetireChatAsync(retired);
        }

        var persistence = new ChatPersistence(project.Root, _locks);
        try
        {
            await persistence.DeleteHistoryAsync(saved, ForgetAsync, _lifetime.Token);
        }
        catch (SessionOwnershipException)
        {
            ReportHistoryInUse();
            return false;
        }
        finally
        {
            RestoreSelectedChat();
        }

        _leadRuns.Remove(id);
        _leadSelected.Remove(id);
        _leadFilters.Remove(id);
        _drafts.Remove(id);
        _unreadTabs.Remove(id);
        _attachments.Remove((project.Root, id));
        _dismissedProviderErrors.Remove(id);
        return true;

        Task ForgetAsync() => UpdateProjectAsync(project.Root, current =>
        {
            var existing = current.Sessions.FirstOrDefault(session => session.Id == id);
            if (existing is null || existing.ActiveRuntime != saved.ActiveRuntime || !existing.PreviousRuntimes.SequenceEqual(saved.PreviousRuntimes))
            {
                throw ChatOwnershipLost();
            }

            var sessions = current.Sessions.Where(session => session.Id != id)
                .Select(session => session.ParentChat == id ? session with { ParentChat = null } : session).ToArray();
            var active = current.SelectedSession == id ? sessions.LastOrDefault(session => session.IsOpen)?.Id : current.SelectedSession;
            var leads = new Dictionary<Guid, Parley.Desktop.Chat.Lead.LeadSnapshot>(current.LeadRuns);
            leads.Remove(id);
            return current with { Sessions = sessions, SelectedSession = active, LeadRuns = leads };
        });
    }

    private void ReportHistoryInUse()
    {
        WorkspaceError.Text = UiText.Get("DeleteChatInUse");
        WorkspaceError.IsVisible = true;
    }
}
