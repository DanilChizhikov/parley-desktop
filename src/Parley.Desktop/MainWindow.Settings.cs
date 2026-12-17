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
    private static readonly (string Group, SettingsCategory[] Categories)[] SettingsGroups =
    [
        ("SettingsGeneralGroup", [SettingsCategory.Appearance, SettingsCategory.Shortcuts]),
        ("SettingsAgentsGroup", [SettingsCategory.Providers, SettingsCategory.McpAndSkills]),
        ("SettingsProjectGroup", [SettingsCategory.Project]),
        ("SettingsAppGroup", [SettingsCategory.Updates]),
    ];

    private Action? _closeSettingsContent;
    private SettingsCategory _settingsCategory;
    private Task _appearanceSave = Task.CompletedTask;

    private void BindSettings()
    {
        SettingsSearch.PlaceholderText = UiText.Get("SearchSettings");
        SettingsSearch.TextChanged += (_, _) => RenderSettingsNavigation();
        LineIcon.Label(CloseSettingsButton, UiText.Get("BackToWorkspace"));
        CloseSettingsButton.Click += (_, _) => CloseSettings();
    }

    private void RenderSettingsNavigation()
    {
        var query = SettingsSearch.Text?.Trim() ?? string.Empty;
        var controls = SettingsCategories.Children;
        controls.Clear();
        for (var index = 0; index < SettingsGroups.Length; index++)
        {
            var group = SettingsGroups[index];
            var matching = group.Categories.Where(category => UiText.Get("Settings" + category)
                .Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            if (matching.Length == 0)
            {
                continue;
            }
            var heading = Typography.Text(UiText.Get(group.Group).ToUpperInvariant(), "section-label");
            heading.Margin = new Thickness(8, 12, 0, 4);
            controls.Add(heading);
            for (var item = 0; item < matching.Length; item++)
            {
                var category = matching[item];
                var label = Typography.Text(UiText.Get("Settings" + category), "label");
                var icon = new LineIcon { Width = 15, Height = 15, Data = SettingsIcon(category) };
                icon.Classes.Add("muted");
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icon, label } };
                var button = new Button { Content = row };
                button.Classes.AddRange(["quiet", "navigation", "settings-item"]);
                button.Classes.Set("selected", category == _settingsCategory);
                button.Click += (_, _) => OpenSettings(category);
                controls.Add(button);
            }
        }
    }

    private static Avalonia.Media.Geometry SettingsIcon(SettingsCategory category) => category switch
    {
        SettingsCategory.Providers => IconGeometry.Bot,
        SettingsCategory.McpAndSkills => IconGeometry.Plug,
        SettingsCategory.Project => IconGeometry.GitBranch,
        SettingsCategory.Updates => IconGeometry.Download,
        SettingsCategory.Shortcuts => IconGeometry.Command,
        _ => IconGeometry.Settings,
    };

    private void OpenSettings(SettingsCategory category)
    {
        _closeSettingsContent?.Invoke();
        _closeSettingsContent = null;
        ProviderSave.Content = null;
        ProviderFooter.IsVisible = false;
        _settingsCategory = category;
        RenderSettingsNavigation();
        WorkspaceView.IsVisible = false;
        SettingsView.IsVisible = true;
        UpdateScreenChrome();
        RenderStatusBar(Project, Chat);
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
            case SettingsCategory.Shortcuts:
                SettingsContent.Content = ShortcutReference.Create();
                break;
        }
    }

    private void CloseSettings()
    {
        _closeSettingsContent?.Invoke();
        _closeSettingsContent = null;
        SettingsContent.Content = null;
        ProviderSave.Content = null;
        SettingsView.IsVisible = false;
        WorkspaceView.IsVisible = true;
        UpdateScreenChrome();
        RenderStatusBar(Project, Chat);
        if (!PromptInput.Focus())
        {
            PreferencesButton.Focus();
        }
    }

    private void OpenProjectSettingsFor(string root) => RunAsync(async () =>
    {
        await SelectProjectAsync(root);
        if (WorkspacePaths.Equal(Project?.Root, root))
        {
            OpenSettings(SettingsCategory.Project);
        }
    });

    private void ShowPreferences(bool appearance, WorkspaceProject? selected = null)
    {
        var project = selected ?? Project;
        var instructions = project is null ? null : project.Instructions ?? string.Empty;
        var editor = new PreferencesEditor(_workspace.Preferences, appearance, instructions);
        if (appearance)
        {
            editor.Saved += (preferences, _) =>
            {
                ApplyWorkspaceTheme(preferences.Theme);
                _workspace = _workspace with { Preferences = CopyAppearance(_workspace.Preferences, preferences) };
                _appearanceSave = SaveAppearanceAsync(_appearanceSave, preferences);
                RenderChat();
            };
            SettingsContent.Content = editor;
            return;
        }

        editor.Saved += (preferences, updatedInstructions) => RunAsync(async () =>
        {
            _workspace = await _store.UpdateAsync(state =>
            {
                var settings = state.Preferences with
                {
                    AutoMerge = preferences.AutoMerge,
                    DefaultPermission = preferences.DefaultPermission, MaxDelegationHops = preferences.MaxDelegationHops
                };
                var updated = state with { Preferences = settings };
                if (project is not null && updated.Find(project.Root) is { } current)
                {
                    updated = updated.Put(current with { Instructions = updatedInstructions });
                }

                return updated;
            }, _lifetime.Token);
            var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("PreferencesSaved"));
            ShowToast(toast);
        });
        if (project is null)
        {
            SettingsContent.Content = editor;
            return;
        }

        var shared = SharedSettings(project.Root);
        var trusted = shared is { } current && project.TrustedSettingsFingerprint == current.Fingerprint;
        var sharedEditor = new SharedSettingsEditor(shared?.Settings ?? new Configuration.ProjectSharedSettings(), trusted);
        sharedEditor.TrustRequested += () => RunAsync(async () =>
        {
            if (shared is { } snapshot && SharedSettings(project.Root)?.Fingerprint == snapshot.Fingerprint)
            {
                await UpdateProjectAsync(project.Root, current => current with { TrustedSettingsFingerprint = snapshot.Fingerprint });
                ShowPreferences(false, _workspace.Find(project.Root));
            }
        });
        sharedEditor.Saved += settings => RunAsync(async () =>
        {
            await SaveSharedSettingsAsync(project.Root, settings);
            var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("SharedSettingsSaved"));
            ShowToast(toast);
        });
        var divider = new Border { Margin = new Thickness(0, 8) };
        divider.Classes.Add("divider");
        var projects = _workspace.Projects;
        var picker = new ComboBox
        {
            ItemsSource = projects.Select(item => item.Name).ToArray(),
            SelectedIndex = projects.ToList().IndexOf(project),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var label = UiText.Get("ProjectSelector");
        Avalonia.Automation.AutomationProperties.SetName(picker, label);
        ToolTip.SetTip(picker, project.Root);
        picker.SelectionChanged += (_, _) =>
        {
            var index = picker.SelectedIndex;
            if (index >= 0 && index < projects.Count && projects[index] != project)
            {
                ShowPreferences(false, _workspace.Find(projects[index].Root));
            }
        };
        var selector = new StackPanel { Spacing = 4, Children = { Typography.Text(label, "label"), picker } };
        SettingsContent.Content = new StackPanel { Spacing = 16, Children = { selector, editor, divider, sharedEditor } };
    }

    private async Task SaveAppearanceAsync(Task previous, WorkspacePreferences preferences)
    {
        try
        {
            await previous;
            await _store.UpdateAsync(state => state with { Preferences = CopyAppearance(state.Preferences, preferences) }, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
    }

    private static WorkspacePreferences CopyAppearance(WorkspacePreferences current, WorkspacePreferences changes) =>
        current with
        {
            Theme = changes.Theme, ShowReasoning = changes.ShowReasoning,
            GroupReadAndSearch = changes.GroupReadAndSearch, OpenSignInLinks = changes.OpenSignInLinks
        };

    private void ShowProviders(BackendProfile? selected = null)
    {
        var profiles = _workspace.ProfilesFor(Project).ToList();
        var list = new StackPanel { Spacing = 6 };
        var editorHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var add = new Button { Content = UiText.Get("AddProfile") };
        add.Classes.Add("small");
        var duplicate = LineIcon.CompactButton(IconGeometry.Copy, UiText.Get("DuplicateProfile"));
        var remove = LineIcon.CompactButton(IconGeometry.Trash, UiText.Get("RemoveProfile"));
        remove.Classes.Add("danger");
        var addMenu = new MenuFlyout();
        BackendKind[] kinds = [BackendKind.Claude, BackendKind.Codex, BackendKind.OpenAi];
        var actions = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = { add, duplicate, remove } };
        var subtitle = Typography.Text(UiText.Get("ProfilesHint"), "muted small");
        subtitle.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var navigation = new StackPanel { Spacing = 8, Children = { list, actions } };
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("184,*"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 20, RowSpacing = 16, Children = { navigation, editorHost }
        };
        Grid.SetColumn(editorHost, 1);
        layout.SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 620;
            layout.ColumnDefinitions[0].Width = compact ? GridLength.Star : new GridLength(184);
            layout.ColumnDefinitions[1].Width = compact ? new GridLength(0) : GridLength.Star;
            Grid.SetColumn(editorHost, compact ? 0 : 1);
            Grid.SetRow(editorHost, compact ? 1 : 0);
        };
        SettingsContent.Content = new StackPanel { Spacing = 20, Children = { subtitle, layout } };

        BackendProfile? current = null;
        var rows = new List<(BackendProfile Profile, Button Row)>();
        void Select(BackendProfile profile)
        {
            for (var index = 0; index < rows.Count; index++)
            {
                rows[index].Row.Classes.Set("selected", ReferenceEquals(rows[index].Profile, profile));
            }

            Edit(profile.Id == Guid.Empty && profile != Project?.Profile ? profile with { Id = Guid.NewGuid() } : profile);
        }

        void Edit(BackendProfile profile)
        {
            current = profile;
            var project = Project;
            var legacy = profile.Id == Guid.Empty && project?.Profile == profile;
            var scope = legacy && project is not null ? project.Root : profile.Id.ToString("N");
            var folder = project?.Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var editor = new BackendSettingsEditor(_settings, profile, (scope, _backend, _processes, folder));
            duplicate.IsEnabled = profile.Kind != BackendKind.None;
            remove.IsEnabled = profile.Id != Guid.Empty && _workspace.BackendProfiles.Contains(profile) && profiles.Count > 1;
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
                        var updated = state.BackendProfiles.Where(value => value.Id != id).Append(saved).ToArray();
                        return state with { BackendProfiles = updated };
                    }, _lifetime.Token);
                }

                if (wasSelected && Project is not null && Chat?.CanSend != false)
                {
                    await SaveComposerSelectionAsync(saved, ComposerMode);
                }

                var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Format("ProfileSaved", saved.DisplayName));
                ShowToast(toast);
                if (SettingsView.IsVisible && _settingsCategory == SettingsCategory.Providers)
                {
                    ShowProviders(saved);
                }

                RenderChat();
            };
            ProviderHint.Text = UiText.Get("ProfileApplyHint");
            ProviderSave.Content = editor.SaveButton;
            ProviderFooter.IsVisible = true;
            editorHost.Content = editor;
            Motion.FadeIn(editor);
        }

        for (var index = 0; index < profiles.Count; index++)
        {
            var profile = profiles[index];
            var row = ProfileRow(profile);
            row.Click += (_, _) => Select(profile);
            rows.Add((profile, row));
            list.Children.Add(row);
        }

        for (var index = 0; index < kinds.Length; index++)
        {
            var kind = kinds[index];
            var item = new MenuItem { Header = BackendSettingsEditor.BackendName(kind), Icon = MenuIcon(ProfileIcon(kind)) };
            item.Click += (_, _) =>
            {
                for (var position = 0; position < rows.Count; position++)
                {
                    rows[position].Row.Classes.Set("selected", false);
                }

                var name = UniqueProfileName(BackendSettingsEditor.BackendName(kind), profiles);
                Edit(new BackendProfile(kind) { Id = Guid.NewGuid(), Name = name });
            };
            addMenu.Items.Add(item);
        }

        add.Flyout = addMenu;
        duplicate.Click += (_, _) =>
        {
            if (current is { } profile)
            {
                var name = UniqueProfileName(profile.DisplayName, profiles);
                Edit(profile with { Id = Guid.NewGuid(), SecretReference = null, SecretHint = null, Name = name });
            }
        };
        remove.Click += (_, _) => RunAsync(async () =>
        {
            if (current is not { } profile)
            {
                return;
            }

            var heading = UiText.Get("RemoveProfile");
            var message = UiText.Format("RemoveProfileConfirmation", profile.DisplayName);
            if (await ChoiceDialog.ShowDangerAsync(this, (heading, message), UiText.Get("Delete"), UiText.Get("CancelAction")) != 0)
            {
                return;
            }

            _workspace = await _store.UpdateAsync(state =>
            {
                var updated = state.BackendProfiles.Where(value => value.Id != profile.Id).ToArray();
                return state with { BackendProfiles = updated };
            }, _lifetime.Token);
            ShowProviders();
        });

        var initial = selected is null ? null : profiles.FirstOrDefault(profile => profile == selected || profile.Id == selected.Id && selected.Id != Guid.Empty);
        if ((initial ?? profiles.FirstOrDefault()) is { } first)
        {
            Select(first);
        }
    }

    private Button ProfileRow(BackendProfile profile)
    {
        var icon = new ProviderBadge(profile.Kind);
        var name = new TextBlock
        {
            Text = profile.DisplayName, FontWeight = Avalonia.Media.FontWeight.Medium, MaxWidth = 136,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var detail = profile.Kind == BackendKind.OpenAi ? profile.Endpoint ?? string.Empty : BackendSettingsEditor.BackendName(profile.Kind);
        if (!string.IsNullOrWhiteSpace(profile.Model))
        {
            detail += " · " + profile.Model;
        }

        var description = Typography.Text(detail, "path");
        description.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        var heading = new WrapPanel { ItemSpacing = 6, LineSpacing = 3, Children = { name } };
        if (ComposerProfile.SameAccount(profile))
        {
            var chip = new Border { Child = new TextBlock { Text = UiText.Get("ActiveProfile") } };
            chip.Classes.Add("badge");
            chip.Classes.Add("success");
            ToolTip.SetTip(chip, UiText.Get("ActiveProfileHint"));
            heading.Children.Add(chip);
        }

        var text = new StackPanel { Spacing = 3, Children = { heading, description } };
        Grid.SetColumn(text, 1);
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { icon, text } };
        var row = new Button { Content = content };
        row.Classes.AddRange(["quiet", "navigation", "provider-profile"]);
        return row;
    }

    private static Avalonia.Media.Geometry ProfileIcon(BackendKind kind) => kind switch
    {
        BackendKind.Claude => IconGeometry.Sparkles,
        BackendKind.Codex => IconGeometry.Terminal,
        BackendKind.OpenAi => IconGeometry.Server,
        _ => IconGeometry.Plug,
    };

    private static string UniqueProfileName(string name, IReadOnlyList<BackendProfile> profiles)
    {
        var candidate = name;
        for (var suffix = 2; profiles.Any(profile => profile.DisplayName == candidate); suffix++)
        {
            candidate = $"{name} {suffix}";
        }

        return candidate;
    }

    private async Task ShowConfigurationAsync()
    {
        var root = Project?.Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configuration = await _configurations.LoadAsync(root, _lifetime.Token);
        if (!SettingsView.IsVisible || _settingsCategory != SettingsCategory.McpAndSkills)
        {
            return;
        }

        var folder = Path.Combine(root, ".parley");
        var panel = new ConfigurationPanel(configuration, folder, _configurations.GlobalFolder);
        var chat = Chat;
        panel.ShowDefaults(_workspace.DefaultsFor(Project).DisabledServers);
        panel.UpdateServers(chat?.McpStatuses);
        panel.DefaultChanged += (name, enabled) => RunAsync(async () =>
        {
            string[] disabled = enabled ? [] : [name];
            _workspace = await _store.UpdateAsync(state => state.WithServerDefaults(root, [name], disabled), _lifetime.Token);
            panel.ShowDefaults(_workspace.DefaultsFor(Project).DisabledServers);
        });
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

        if (!SettingsView.IsVisible || _settingsCategory != SettingsCategory.McpAndSkills)
        {
            return;
        }

        var defaults = new ContentControl { Content = ConfigurationDefaults(configuration) };
        var libraryEditor = new McpLibraryEditor(json, library);
        panel.ImportRequested += () => RunAsync(async () =>
        {
            var current = await library.ReadServersAsync(_lifetime.Token);
            if (json.Text != current)
            {
                status.Text = UiText.Get("ImportDirty");
                ShowImportError("ImportDirty");
                return;
            }

            if (await ImportServersAsync(Project?.Root))
            {
                json.Text = await library.ReadServersAsync(_lifetime.Token);
                libraryEditor.Reload();
                panel.ShowDefaults(_workspace.DefaultsFor(Project).DisabledServers);
                await RefreshServersAsync();
            }
        });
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
                    chat.RefreshSkills(configuration.Skills, configuration.ClaudeSkills);
                }
            }
        }
    }

    private Control ConfigurationDefaults(ProjectConfiguration configuration, bool expanded = false)
    {
        var content = new StackPanel { Spacing = 6 };
        var defaults = _workspace.DefaultsFor(Project);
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
            var root = Project?.Root ?? string.Empty;
            var flags = servers.Where(item => item.IsChecked != true).Select(item => (string)item.Content!).ToArray();
            var invocations = (skills.Text ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(invocation => invocation.TrimStart('/').TrimStart()).Where(invocation => invocation.Length > 0)
                .GroupBy(AutoSkillQueue.SkillName, StringComparer.Ordinal).Select(group => group.Last()).ToArray();
            _workspace = await _store.UpdateAsync(state =>
            {
                var updated = state.WithServerDefaults(root, configured, flags);
                return updated with { DefaultChatOptions = updated.DefaultChatOptions with { AutoSkills = invocations } };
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
        button.Classes.Add("primary");
        button.Click += (_, _) => RestartForUpdate();
        var status = Typography.Text(UiText.Get("UpdatesCurrent"), "muted small");
        button.IsVisible = _preparedUpdate is not null;
        status.IsVisible = !button.IsVisible;
        var check = DetailButton("CheckUpdates", () => RunAsync(async () =>
        {
            if (_updateCheck.IsCompleted)
            {
                _updateCheck = PrepareUpdateAsync();
                await _updateCheck;
            }
        }));
        check.IsEnabled = _updates is not null && _updateCheck.IsCompleted;
        var updateActions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { button, check } };
        var banner = new Border
        {
            Child = new StackPanel { Spacing = 8, Children = { status, updateActions } }, Padding = new Thickness(14)
        };
        banner.Classes.AddRange(["callout", _preparedUpdate is null ? "neutral" : "success"]);
        var selected = _workspace.Preferences.UpdateChannel == DesktopUpdateChannel.None
            ? _updates?.Channel ?? DesktopUpdateChannel.Stable : _workspace.Preferences.UpdateChannel;
        var channel = new ComboBox
        {
            ItemsSource = new[] { UiText.Get("StableUpdateChannel"), UiText.Get("PreviewUpdateChannel") },
            SelectedIndex = selected == DesktopUpdateChannel.Preview ? 1 : 0, MinWidth = 120
        };
        var automatic = new ToggleSwitch
        {
            IsChecked = _workspace.Preferences.DownloadUpdatesAutomatically, OnContent = null, OffContent = null, MinWidth = 0
        };
        Avalonia.Automation.AutomationProperties.SetName(channel, UiText.Get("UpdateChannel"));
        Avalonia.Automation.AutomationProperties.SetName(automatic, UiText.Get("DownloadUpdatesAutomatically"));
        channel.SelectionChanged += (_, _) => SaveUpdatePreferences();
        automatic.IsCheckedChanged += (_, _) => SaveUpdatePreferences();
        var channelRow = UpdateRow("UpdateChannel", channel);
        var automaticRow = UpdateRow("DownloadUpdatesAutomatically", automatic);
        var divider = new Border();
        divider.Classes.Add("divider");
        var list = new Border { Child = new StackPanel { Children = { channelRow, divider, automaticRow } } };
        list.Classes.Add("settings-list");
        var hint = Typography.Text(UiText.Get("UpdatePreferencesHint"), "muted small");
        hint.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var title = Typography.Text(UiText.Get("PreviewChat"), "heading");
        var description = Typography.Text(UiText.Get("PreviewChatHint"), "muted small");
        description.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var preview = DetailButton("PreviewChat", ShowPreview);
        var content = new StackPanel { Spacing = 16, Children = { banner, list, hint, title, description, preview } };
        if (_preparedUpdate is { NotesMarkdown.Length: > 0 } prepared)
        {
            var notes = ChatMarkdown.Render(prepared.NotesMarkdown);
            var heading = UiText.Format("ReleaseNotes", prepared.Version);
            content.Children.Add(new Expander { Header = heading, Content = notes });
        }

        SettingsContent.Content = content;

        void SaveUpdatePreferences() => RunAsync(async () =>
        {
            var preference = channel.SelectedIndex == 1 ? DesktopUpdateChannel.Preview : DesktopUpdateChannel.Stable;
            var download = automatic.IsChecked == true;
            _workspace = await _store.UpdateAsync(state => state with
            {
                Preferences = state.Preferences with { UpdateChannel = preference, DownloadUpdatesAutomatically = download }
            }, _lifetime.Token);
        });
    }

    private static Grid UpdateRow(string key, Control control)
    {
        var name = Typography.Text(UiText.Get(key), string.Empty);
        name.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { name, control } };
        row.Classes.Add("settings-row");
        Grid.SetColumn(control, 1);
        return row;
    }

}
