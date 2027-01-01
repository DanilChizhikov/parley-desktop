using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private RolePresetCatalog _roleCatalog = new();

    private void RenderRoleMenu()
    {
        if (NewRoleButton.Flyout is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        foreach (var role in _roleCatalog.Roles.Values)
        {
            var item = new MenuItem { Header = RoleLabel(role) };
            if (!string.IsNullOrWhiteSpace(role.Description))
            {
                ToolTip.SetTip(item, role.Description);
            }

            item.Click += (_, _) => RunAsync(() => NewSessionAsync(role));
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var worktree = new MenuItem { Header = UiText.Get("NewWorktreeChat"), IsVisible = Project?.IsMultiFolder != true };
        worktree.Click += (_, _) => RunAsync(() => ShowNewWorktreeAsync(Project?.Root));
        menu.Items.Add(worktree);
        var reload = new MenuItem { Header = UiText.Get("ReloadRoles") };
        reload.Click += (_, _) => RunAsync(async () =>
        {
            await ReloadRolesAsync();
            if (_roleCatalog.Invalid.Count > 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_closing)
                    {
                        OpenSettings(SettingsCategory.McpAndSkills);
                    }
                });
            }
        });
        menu.Items.Add(reload);
        var preferences = new MenuItem { Header = UiText.Get("RoleDirectory") };
        preferences.Click += (_, _) => OpenSettings(SettingsCategory.McpAndSkills);
        menu.Items.Add(preferences);
    }

    private async Task ReloadRolesAsync()
    {
        var library = Path.Combine(_configurations.GlobalFolder, "skills");
        var directory = _workspace.Preferences.RoleDirectory;
        var token = _lifetime.Token;
        _roleCatalog = await Task.Run(() => RolePresetCatalog.ReadAsync(library, directory, token), token);
        RenderRoleMenu();
    }

    private Control CreateRoleSettings()
    {
        var folderLabel = UiText.Get("RoleDirectory");
        var folder = new TextBox { Text = _workspace.Preferences.RoleDirectory, IsReadOnly = true, PlaceholderText = folderLabel };
        AutomationProperties.SetName(folder, folderLabel);
        var diagnostics = new StackPanel { Spacing = 4 };
        var title = SettingsLayout.Text(folderLabel, "strong");
        var roles = SettingsLayout.Text(string.Empty, "mono faint");
        var labels = new StackPanel { Spacing = 3, Children = { title, roles } };
        ToolTip.SetTip(title, UiText.Get("RoleDirectoryHelp"));
        var clear = new Button { Content = UiText.Get("ClearRoleDirectory"), Classes = { "small", "quiet" } };
        var browse = DetailButton("BrowseRoleDirectory", () => RunAsync(async () =>
        {
            var picker = new FolderPickerOpenOptions { Title = folderLabel };
            var choices = await StorageProvider.OpenFolderPickerAsync(picker);
            if (choices.FirstOrDefault()?.TryGetLocalPath() is { } path)
            {
                await SaveRoleDirectoryAsync(path);
                UpdateDetails();
            }
        }));
        clear.Click += (_, _) => RunAsync(async () =>
        {
            await SaveRoleDirectoryAsync(null);
            UpdateDetails();
        });
        var reload = DetailButton("ReloadRoles", () => RunAsync(async () =>
        {
            await ReloadRolesAsync();
            UpdateDetails();
        }));
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { browse, clear, reload } };
        var heading = SettingsLayout.Header(labels, actions);
        var content = new StackPanel
        {
            Spacing = 8, Margin = new Avalonia.Thickness(14, 12), Children = { heading, folder }
        };
        var list = SettingsLayout.List(content);
        var section = SettingsLayout.Section("RoleSettings", list, diagnostics);
        UpdateDetails();
        return section;

        void UpdateDetails()
        {
            folder.Text = _workspace.Preferences.RoleDirectory;
            roles.Text = string.Join(", ", _roleCatalog.Roles.Keys);
            folder.IsVisible = !string.IsNullOrEmpty(folder.Text);
            clear.IsEnabled = !string.IsNullOrEmpty(folder.Text);
            diagnostics.Children.Clear();
            foreach (var path in _roleCatalog.Invalid)
            {
                var label = DetailLabel(UiText.Format("RoleFileInvalid", path));
                label.Classes.Add("warning");
                diagnostics.Children.Add(label);
            }

            foreach (var path in _roleCatalog.Overrides)
            {
                var label = DetailLabel(UiText.Format("RoleFileOverride", path));
                label.Classes.Add("muted");
                diagnostics.Children.Add(label);
            }
        }
    }

    private async Task SaveRoleDirectoryAsync(string? folder)
    {
        _workspace = await _store.UpdateAsync(state => state with
        {
            Preferences = state.Preferences with { RoleDirectory = folder }
        }, _lifetime.Token);
        await ReloadRolesAsync();
    }

    private static string RoleLabel(RolePreset role)
    {
        var label = role.Name switch
        {
            "orchestrator" => "StartOrchestrator",
            "worker" => "StartWorker",
            "reviewer" => "StartReviewer",
            _ => null
        };
        return role.BuiltIn && label is not null ? UiText.Get(label) : role.Name;
    }

    private BackendProfile? ResolveRoleProfile(RolePreset role, BackendProfile current, WorkspaceProject project)
    {
        var profiles = _workspace.ProfilesFor(project).Select(_workspace.LastChoice).ToArray();
        var selected = role.ResolveProfile(current, profiles);
        if (selected.Error is { } error)
        {
            WorkspaceError.Text = UiText.Format(error, role.PreferredProvider);
            WorkspaceError.IsVisible = true;
        }

        return selected.Profile;
    }
}
