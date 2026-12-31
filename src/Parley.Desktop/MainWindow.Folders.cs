using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly string _projectsDirectory;

    private void ShowProjectMenu()
    {
        var menu = new MenuFlyout();
        var single = new MenuItem { Header = "Add folder…" };
        single.Click += (_, _) => RunAsync(AddProjectAsync);
        var multiple = new MenuItem { Header = "New multi-folder project…" };
        multiple.Click += (_, _) => RunAsync(() => ManageFoldersAsync(null));
        menu.Items.Add(single);
        menu.Items.Add(multiple);
        menu.ShowAt(AddProjectButton);
    }

    private async Task ManageFoldersAsync(WorkspaceProject? project)
    {
        var dialog = new ProjectFoldersDialog(this, project);
        if (await dialog.ShowDialog(this) is not { } edit)
            return;
        if ((project is null || WorkspacePaths.Equal(project.Root, Project?.Root)) &&
            !await FilePane.CloseForWorkspaceChangeAsync(this))
            return;

        if (project is null)
        {
            var id = Guid.NewGuid().ToString("N");
            var root = Path.Combine(_projectsDirectory, id);
            Directory.CreateDirectory(root);
            var profile = new BackendProfile(BackendKind.None);
            var created = new WorkspaceProject(root, profile)
            {
                DisplayName = edit.Name, Folders = edit.Folders, DraftMode = _workspace.Preferences.DefaultPermission
            };
            _workspace = await _store.UpdateAsync(state => state.Put(created) with { SelectedProject = root }, _lifetime.Token);
            RestoreSelectedChat();
            ProjectPane.SelectedItem = ChatTab;
            PromptInput.Focus();
            return;
        }

        await _selectionLoad;
        var chats = _chats.Values.Where(chat => WorkspacePaths.Equal(chat.Root, project.Root)).ToArray();
        if (chats.Any(chat => chat.IsRunning || chat.PreventRetirement || chat.HasBackgroundWork))
            throw new AgentBackendException("folders_in_use", "Stop active work before changing project folders.");
        await UpdateProjectAsync(project.Root, current =>
        {
            if (!current.Folders.SequenceEqual(project.Folders))
                throw new IOException("The project folders changed. Reopen the project before editing.");
            return current with { DisplayName = edit.Name, Folders = edit.Folders };
        });
        if (!project.Folders.SequenceEqual(edit.Folders))
        {
            for (var i = 0; i < chats.Length; i++)
            {
                var chat = chats[i];
                _chats.Remove(chat.Session.Id);
                await RetireChatAsync(chat);
            }
            if (WorkspacePaths.Equal(Project?.Root, project.Root))
                RestoreSelectedChat();
        }
        if (SettingsView.IsVisible)
            ShowPreferences(false, _workspace.Find(project.Root));
        RenderChat();
    }
}
