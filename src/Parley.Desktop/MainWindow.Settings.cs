using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private static readonly SettingsCategory[] Categories =
        [SettingsCategory.Appearance, SettingsCategory.Providers, SettingsCategory.Project, SettingsCategory.McpAndSkills, SettingsCategory.Updates];

    private Action? _closeSettingsContent;
    private bool _selectingSettings;

    private void BindSettings()
    {
        SettingsHeading.Text = UiText.Get("Preferences");
        LineIcon.Label(CloseSettingsButton, UiText.Get("BackToWorkspace"));
        CloseSettingsButton.Click += (_, _) => CloseSettings();
        SettingsCategories.ItemsSource = Categories.Select(category => UiText.Get("Settings" + category)).ToArray();
        SettingsCategories.SelectionChanged += (_, _) =>
        {
            var index = SettingsCategories.SelectedIndex;
            if (!_selectingSettings && index >= 0)
            {
                OpenSettings(Categories[index]);
            }
        };
    }

    private void OpenSettings(SettingsCategory category)
    {
        _closeSettingsContent?.Invoke();
        _closeSettingsContent = null;
        _selectingSettings = true;
        SettingsCategories.SelectedIndex = Array.IndexOf(Categories, category);
        _selectingSettings = false;
        WorkspaceView.IsVisible = false;
        SettingsView.IsVisible = true;
        SettingsSectionHeading.Text = UiText.Get("Settings" + category);
        SettingsScroll.Offset = Vector.Zero;
        switch (category)
        {
            case SettingsCategory.Appearance or SettingsCategory.Project:
                ShowPreferences(category == SettingsCategory.Appearance);
                break;
            case SettingsCategory.Providers:
                ShowProviders(ComposerProfile);
                break;
            case SettingsCategory.McpAndSkills:
                SettingsContent.Content = null;
                RunAsync(ShowConfigurationAsync);
                break;
            case SettingsCategory.Updates:
                ShowUpdates();
                break;
        }
    }

    private void CloseSettings()
    {
        _closeSettingsContent?.Invoke();
        _closeSettingsContent = null;
        SettingsContent.Content = null;
        SettingsView.IsVisible = false;
        WorkspaceView.IsVisible = true;
        if (!PromptInput.Focus())
        {
            PreferencesButton.Focus();
        }
    }

    private void ShowPreferences(bool appearance)
    {
        var project = Project;
        var instructions = project is null ? null : project.Instructions ?? string.Empty;
        var editor = new PreferencesEditor(_workspace.Preferences, appearance, instructions);
        editor.Saved += (preferences, updatedInstructions) => RunAsync(async () =>
        {
            _workspace = await _store.UpdateAsync(state =>
            {
                var settings = appearance
                    ? state.Preferences with { Theme = preferences.Theme, ShowReasoning = preferences.ShowReasoning }
                    : state.Preferences with { AutoMerge = preferences.AutoMerge, UseWorktrees = preferences.UseWorktrees, DefaultPermission = preferences.DefaultPermission };
                var updated = state with { Preferences = settings };
                if (!appearance && project is not null && updated.Find(project.Root) is { } current)
                {
                    updated = updated.Put(current with { Instructions = updatedInstructions });
                }

                return updated;
            }, _lifetime.Token);
            DesktopThemes.Apply(_workspace.Preferences.Theme);
        });
        if (appearance || project is null)
        {
            SettingsContent.Content = editor;
            return;
        }

        var shared = SharedSettings(project.Root);
        var trusted = shared is { } current && project.TrustedSettingsFingerprint == current.Fingerprint;
        var sharedEditor = new SharedSettingsEditor(shared?.Settings ?? new Configuration.ProjectSharedSettings(), trusted);
        sharedEditor.Saved += settings => RunAsync(async () =>
        {
            await SaveSharedSettingsAsync(project.Root, settings);
            var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("SharedSettingsSaved"));
            ShowToast(toast);
        });
        var divider = new Border { Margin = new Thickness(0, 8) };
        divider.Classes.Add("divider");
        SettingsContent.Content = new StackPanel { Spacing = 16, Children = { editor, divider, sharedEditor } };
    }

    private void ShowProviders(BackendProfile? selected = null)
    {
        var profiles = _workspace.ProfilesFor(Project);
        var picker = new ComboBox { ItemsSource = profiles.Select(profile => profile.DisplayName).ToArray() };
        var editorHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var add = new Button { Content = UiText.Get("AddProfile") };
        var duplicate = new Button { Content = UiText.Get("DuplicateProfile") };
        var remove = new Button { Content = UiText.Get("RemoveProfile") };
        var toolbar = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { picker, add, duplicate, remove } };
        SettingsContent.Content = new StackPanel { Spacing = 14, Children = { toolbar, editorHost } };

        BackendProfile? current = null;
        void Edit(BackendProfile profile)
        {
            current = profile;
            var project = Project;
            var legacy = profile.Id == Guid.Empty && project?.Profile == profile;
            var scope = legacy && project is not null ? project.Root : profile.Id.ToString("N");
            var folder = project?.Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var editor = new BackendSettingsEditor(_settings, profile, (scope, _backend, _processes, folder));
            duplicate.IsEnabled = profile.Kind != BackendKind.None;
            remove.IsEnabled = profile.Id != Guid.Empty && _workspace.BackendProfiles.Contains(profile);
            editor.Saved += async saved =>
            {
                var root = project?.Root;
                var wasSelected = ComposerProfile.SameAccount(profile) ||
                    ComposerProfile.Id == Guid.Empty && ComposerProfile.Kind == saved.Kind &&
                    (ComposerProfile.Endpoint is null || legacy);
                if (legacy && root is not null)
                {
                    await UpdateProjectAsync(root, value => value.ChangeProfile(saved));
                }
                else
                {
                    var id = saved.Id;
                    _workspace = await _store.UpdateAsync(state =>
                    {
                        var list = state.BackendProfiles.Where(value => value.Id != id).Append(saved).ToArray();
                        return state with { BackendProfiles = list };
                    }, _lifetime.Token);
                }

                if (wasSelected && Project is not null && Chat?.CanSend != false)
                {
                    await SaveComposerSelectionAsync(saved, ComposerMode);
                }

                if (SettingsView.IsVisible && SettingsCategories.SelectedIndex == Array.IndexOf(Categories, SettingsCategory.Providers))
                {
                    ShowProviders(saved);
                }

                RenderChat();
            };
            editorHost.Content = editor;
        }

        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0)
            {
                var profile = profiles[picker.SelectedIndex];
                Edit(profile.Id == Guid.Empty && profile != Project?.Profile ? profile with { Id = Guid.NewGuid() } : profile);
            }
        };
        add.Click += (_, _) =>
        {
            picker.SelectedIndex = -1;
            Edit(new BackendProfile(BackendKind.None) { Id = Guid.NewGuid() });
        };
        duplicate.Click += (_, _) =>
        {
            if (current is { } profile)
            {
                picker.SelectedIndex = -1;
                Edit(profile with { Id = Guid.NewGuid(), SecretReference = null });
            }
        };
        remove.Click += (_, _) => RunAsync(async () =>
        {
            if (current is not { } profile)
            {
                return;
            }

            _workspace = await _store.UpdateAsync(state =>
            {
                var list = state.BackendProfiles.Where(value => value.Id != profile.Id).ToArray();
                return state with { BackendProfiles = list };
            }, _lifetime.Token);
            ShowProviders();
        });

        var index = selected is null ? 0 : Array.IndexOf(profiles.ToArray(), selected);
        picker.SelectedIndex = Math.Max(0, index);
    }

    private async Task ShowConfigurationAsync()
    {
        var root = Project?.Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configuration = await _configurations.LoadAsync(root, _lifetime.Token);
        if (!SettingsView.IsVisible || SettingsCategories.SelectedIndex != Array.IndexOf(Categories, SettingsCategory.McpAndSkills))
        {
            return;
        }

        var folder = Path.Combine(root, ".parley");
        var panel = new ConfigurationPanel(configuration, folder, _configurations.GlobalFolder);
        var chat = Chat;
        panel.UpdateServers(chat?.McpStatuses);
        if (chat is not null)
        {
            void Update(ProjectChat active) => panel.UpdateServers(active.McpStatuses);
            chat.Changed += Update;
            _closeSettingsContent = () => chat.Changed -= Update;
        }

        var content = new StackPanel { Spacing = 10, Children = { panel } };
        var library = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
        var json = new TextBox { AcceptsReturn = true, MinHeight = 150, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        try
        {
            json.Text = await library.ReadServersAsync(_lifetime.Token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = UiText.Get("McpConfigurationInvalid");
        }

        if (!SettingsView.IsVisible || SettingsCategories.SelectedIndex != Array.IndexOf(Categories, SettingsCategory.McpAndSkills))
        {
            return;
        }

        var defaults = new ContentControl { Content = ConfigurationDefaults(configuration) };
        var libraryEditor = new McpLibraryEditor(json, library);
        libraryEditor.Saved += (_, _) => RunAsync(RefreshServersAsync);
        var reload = DetailButton("ReloadMcpConfiguration", () => RunAsync(RefreshServersAsync));
        var libraryControls = new StackPanel { Spacing = 8, Children = { libraryEditor, reload } };
        content.Children.Add(new Expander { Header = UiText.Get("EditMcpLibrary"), Content = libraryControls });
        var editor = new Expander { Header = UiText.Get("EditMcpJson"), IsExpanded = false };
        var save = DetailButton("Save", () => RunAsync(async () =>
        {
            try
            {
                library.SaveServers(json.Text ?? string.Empty);
                await RefreshServersAsync();
            }
            catch (Exception error) when (error is IOException or ArgumentException or Newtonsoft.Json.JsonException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("McpLibraryInvalid");
            }
        }));
        editor.Content = new StackPanel { Spacing = 6, Children = { json, save } };
        content.Children.Add(editor);
        var credential = new TextBox { PasswordChar = '●', PlaceholderText = UiText.Get("McpCredential") };
        var reference = new TextBox { IsReadOnly = true, IsVisible = false };
        var storeSecret = DetailButton("SaveMcpCredential", () => RunAsync(async () =>
        {
            if (credential.Text is not { Length: > 0 } value)
            {
                return;
            }

            var key = "mcp/" + Guid.NewGuid().ToString("N");
            await _secrets.SetAsync(key, value, _lifetime.Token);
            credential.Text = null;
            reference.Text = $$"""{"secretRef":"{{key}}"}""";
            reference.IsVisible = true;
        }));
        var keychain = new Expander
        {
            Header = UiText.Get("SaveMcpCredential"),
            Content = new StackPanel { Spacing = 6, Children = { credential, storeSecret, reference } }
        };
        content.Children.Add(keychain);

        var skillEditor = new Expander { Header = UiText.Get("EditSkillLibrary"), IsExpanded = false };
        var name = new TextBox { PlaceholderText = UiText.Get("SkillName") };
        var instructions = new TextBox { PlaceholderText = UiText.Get("SkillInstructions"), AcceptsReturn = true, MinHeight = 100 };
        var source = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = UiText.Get("ChooseLibrarySkill") };
        void RefreshSkills()
        {
            try
            {
                source.ItemsSource = library.SkillNames();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillLibraryInvalid");
            }
        }

        source.SelectionChanged += (_, _) =>
        {
            if (source.SelectedItem is not string selected)
            {
                return;
            }

            RunAsync(async () =>
            {
                var markdown = await library.ReadSkillAsync(selected, _lifetime.Token);
                name.Text = selected;
                instructions.Text = markdown;
            });
        };
        RefreshSkills();
        var newSkill = DetailButton("NewLibrarySkill", () =>
        {
            source.SelectedIndex = -1;
            name.Text = null;
            instructions.Text = null;
            name.Focus();
        });
        var import = DetailButton("ImportSkill", () => RunAsync(async () =>
        {
            var options = new FolderPickerOpenOptions { Title = UiText.Get("ImportSkill") };
            var folders = await StorageProvider.OpenFolderPickerAsync(options);
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } path)
            {
                return;
            }

            try
            {
                var imported = await library.ImportSkillAsync(path, _lifetime.Token);
                RefreshSkills();
                source.SelectedItem = imported;
                status.Text = UiText.Get("FormSaved");
                await RefreshChatSkillsAsync();
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillImportFailed");
            }
        }));
        var saveSkill = DetailButton("Save", () => RunAsync(async () =>
        {
            try
            {
                var skill = name.Text?.Trim() ?? string.Empty;
                var body = instructions.Text ?? string.Empty;
                var markdown = body.StartsWith("---", StringComparison.Ordinal)
                    ? body : $"---\nname: {skill}\ndescription: {skill}\n---\n{body}";
                library.SaveSkill(skill, markdown);
                RefreshSkills();
                status.Text = UiText.Get("FormSaved");
                await RefreshChatSkillsAsync();
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillLibraryInvalid");
            }
        }));
        saveSkill.Classes.Add("primary");
        var remove = DetailButton("DeleteLibrarySkill", () => RunAsync(async () =>
        {
            if (source.SelectedItem is not string selected)
            {
                return;
            }

            var title = UiText.Get("DeleteLibrarySkill");
            var message = UiText.Format("DeleteLibrarySkillConfirm", selected);
            var confirmed = await ChoiceDialog.ShowAsync(this, (title, message), title, UiText.Get("CancelAction"));
            if (confirmed != 0)
            {
                return;
            }

            library.DeleteSkill(selected);
            name.Text = null;
            instructions.Text = null;
            RefreshSkills();
            await RefreshChatSkillsAsync();
        }));
        remove.Classes.Add("danger");
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { newSkill, import, saveSkill, remove } };
        skillEditor.Content = new StackPanel { Spacing = 6, Children = { source, name, instructions, actions } };
        content.Children.Add(skillEditor);
        content.Children.Add(CreateRoleSettings());
        content.Children.Add(defaults);
        content.Children.Add(status);
        SettingsContent.Content = content;

        async Task RefreshServersAsync()
        {
            var current = await RefreshMcpConfigurationsAsync(root);
            var expanded = defaults.Content is Expander { IsExpanded: true };
            defaults.Content = ConfigurationDefaults(current, expanded);
            panel.RefreshConfiguration(current, chat?.McpStatuses);
            status.Text = UiText.Get(current.McpError is null ? "McpConfigurationRefreshed" : "McpConfigurationInvalid");
        }
    }

    private async Task<ProjectConfiguration> RefreshMcpConfigurationsAsync(string root)
    {
        var token = _lifetime.Token;
        var current = await _configurations.LoadAsync(root, token);
        var chats = _chats.Values.ToArray();
        foreach (var group in chats.GroupBy(chat => chat.Root, WorkspacePaths.Comparer))
        {
            var configuration = WorkspacePaths.Equal(group.Key, root) ? current : await _configurations.LoadAsync(group.Key, token);
            foreach (var chat in group)
            {
                if (_chats.Find(chat.Session.Id) == chat)
                {
                    chat.RefreshConfiguration(configuration);
                }
            }
        }

        return current;
    }

    private async Task RefreshChatSkillsAsync()
    {
        await ReloadRolesAsync();
        var chats = _chats.Values.ToArray();
        foreach (var group in chats.GroupBy(chat => chat.Root, WorkspacePaths.Comparer))
        {
            var configuration = await _configurations.LoadAsync(group.Key, _lifetime.Token);
            foreach (var chat in group)
            {
                if (_chats.Find(chat.Session.Id) == chat)
                {
                    chat.RefreshSkills(configuration.Skills);
                }
            }
        }
    }

    private Control ConfigurationDefaults(ProjectConfiguration configuration, bool expanded = false)
    {
        var content = new StackPanel { Spacing = 6 };
        var defaults = _workspace.DefaultChatOptions;
        var servers = configuration.Servers.Select(name => new CheckBox
        {
            Content = name, IsChecked = !defaults.DisabledServers.Contains(name, StringComparer.Ordinal)
        }).ToArray();
        if (servers.Length > 0)
        {
            var label = DetailLabel(UiText.Get("DefaultMcpServers"));
            content.Children.Add(label);
            for (var index = 0; index < servers.Length; index++)
            {
                content.Children.Add(servers[index]);
            }
        }

        var labelText = UiText.Get("DefaultAutoSkills");
        var skills = new TextBox { Text = string.Join('\n', defaults.AutoSkills), AcceptsReturn = true, MinHeight = 65 };
        Avalonia.Automation.AutomationProperties.SetName(skills, labelText);
        var message = DetailLabel(string.Empty);
        message.Classes.Add("muted");
        var save = DetailButton("Save", () => RunAsync(async () =>
        {
            var configured = configuration.Servers;
            var disabled = _workspace.DefaultChatOptions.DisabledServers.Except(configured, StringComparer.Ordinal);
            var flags = servers.Where(item => item.IsChecked != true).Select(item => (string)item.Content!);
            var invocations = (skills.Text ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(invocation => invocation.TrimStart('/').TrimStart()).Where(invocation => invocation.Length > 0)
                .GroupBy(AutoSkillQueue.SkillName, StringComparer.Ordinal).Select(group => group.Last()).ToArray();
            var merged = disabled.Union(flags, StringComparer.Ordinal).ToArray();
            _workspace = await _store.UpdateAsync(state => state with
            {
                DefaultChatOptions = state.DefaultChatOptions with { AutoSkills = invocations, DisabledServers = merged }
            }, _lifetime.Token);
            message.Text = UiText.Get("FormSaved");
        }));
        save.Classes.Add("primary");
        content.Children.Add(DetailLabel(labelText));
        content.Children.Add(skills);
        content.Children.Add(save);
        content.Children.Add(message);
        return new Expander { Header = UiText.Get("NewChatDefaults"), Content = content, IsExpanded = expanded };
    }

    private void ShowUpdates()
    {
        var button = new Button { Content = UpdateButtonLabel.Text };
        button.Click += (_, _) => RestartForUpdate();
        var status = new TextBlock { Text = UiText.Get("UpdatesCurrent") };
        button.IsVisible = _preparedUpdate is not null;
        status.IsVisible = !button.IsVisible;
        var preview = DetailButton("PreviewChat", ShowPreview);
        var content = new StackPanel { Spacing = 8, Children = { status, button, preview } };
        if (_preparedUpdate is { NotesMarkdown.Length: > 0 } prepared)
        {
            var notes = ChatMarkdown.Render(prepared.NotesMarkdown);
            var heading = UiText.Format("ReleaseNotes", prepared.Version);
            content.Children.Add(new Expander { Header = heading, Content = notes });
        }

        SettingsContent.Content = content;
    }

}
