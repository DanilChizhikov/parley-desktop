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
    private Button? _settingsRestartUpdate;
    private Task _appearanceSave = Task.CompletedTask;

    private void BindSettings()
    {
        SettingsSearch.PlaceholderText = UiText.Get("SearchSettings");
        SettingsSearch.TextChanged += (_, _) => RenderSettingsNavigation();
        SettingsCard.SizeChanged += (_, args) =>
        {
            var inset = args.NewSize.Width <= 520 ? 16 : 32;
            SettingsPage.Padding = new Thickness(inset, 28, inset, 48);
            ProviderFooter.Padding = new Thickness(inset, 0, inset, 6);
        };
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
            var heading = Typography.Text(UiText.Get(group.Group).ToUpperInvariant(), "settings-group");
            controls.Add(heading);
            for (var item = 0; item < matching.Length; item++)
            {
                var category = matching[item];
                var label = Typography.Text(UiText.Get("Settings" + category), string.Empty);
                var icon = new LineIcon { Width = 14, Height = 14, Data = SettingsIcon(category), VerticalAlignment = VerticalAlignment.Center };
                icon.Classes.Add("muted");
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { icon, label } };
                var button = new Button { Content = row };
                Avalonia.Automation.AutomationProperties.SetName(button, label.Text);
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
        _settingsRestartUpdate = null;
        _settingsCategory = category;
        RenderSettingsNavigation();
        WorkspaceView.IsVisible = false;
        SettingsView.IsVisible = true;
        UpdateScreenChrome();
        RenderStatusBar(Project, Chat);
        SettingsSectionHeading.Text = UiText.Get("Settings" + category);
        SettingsDescription.Text = category switch
        {
            SettingsCategory.Appearance => UiText.Get("SettingsAppearanceDescription"),
            SettingsCategory.Project => UiText.Get("SettingsProjectDescription"),
            SettingsCategory.Providers => UiText.Get("ProfilesHint"),
            SettingsCategory.McpAndSkills => UiText.Get("SettingsMcpDescription"),
            SettingsCategory.Shortcuts => UiText.Get(OperatingSystem.IsMacOS() ? "SettingsShortcutsMacDescription" : "SettingsShortcutsDesktopDescription"),
            _ => string.Empty
        };
        SettingsDescription.IsVisible = !string.IsNullOrEmpty(SettingsDescription.Text);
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
        _settingsRestartUpdate = null;
        SettingsView.IsVisible = false;
        WorkspaceView.IsVisible = !_personalDotMode;
        UpdateScreenChrome();
        RenderStatusBar(Project, Chat);
        if (_personalDotMode)
        {
            PersonalDotRailButton.Focus();
            return;
        }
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
            var expectedPolicy = _workspace.Preferences;
            if (preferences.AutoApprovalPolicy == ChatAutoApprovalPolicy.AllowAllOrdinary &&
                expectedPolicy.AutoApprovalPolicy != ChatAutoApprovalPolicy.AllowAllOrdinary &&
                await ChoiceDialog.ShowDangerAsync(this, (UiText.Get("ChatAutoApprovalAllowAllTitle"), UiText.Get("ChatAutoApprovalAllowAllWarning")),
                    UiText.Get("ChatAutoApprovalAllowAllConfirm"), UiText.Get("CancelAction")) != 0)
                return;

            _workspace = await _store.UpdateAsync(state =>
            {
                if (state.Preferences.AutoApprovalPolicyRevision != expectedPolicy.AutoApprovalPolicyRevision)
                    throw new InvalidOperationException("The chat auto-approval policy changed. Reopen preferences.");
                var settings = state.Preferences with
                {
                    AutoMerge = preferences.AutoMerge,
                    DefaultPermission = preferences.DefaultPermission, MaxDelegationHops = preferences.MaxDelegationHops,
                    AutoApprovalPolicy = preferences.AutoApprovalPolicy,
                    AutoApprovalPolicyRevision = preferences.AutoApprovalPolicy == state.Preferences.AutoApprovalPolicy
                        ? state.Preferences.AutoApprovalPolicyRevision : Guid.NewGuid()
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
                sharedEditor.SetNeedsTrust(false);
            }
        });
        sharedEditor.Saved += settings => RunAsync(async () =>
        {
            await SaveSharedSettingsAsync(project.Root, settings);
            sharedEditor.SetNeedsTrust(false);
            var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("SharedSettingsSaved"));
            ShowToast(toast);
        });
        var projects = _workspace.Projects;
        var picker = new ComboBox
        {
            ItemsSource = projects.Select(item => item.Name).ToArray(),
            SelectedIndex = projects.ToList().IndexOf(project),
            Width = 260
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
                SettingsScroll.Offset = Vector.Zero;
            }
        };
        var path = Typography.Text(project.Root, "mono faint");
        path.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        path.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(path, project.Root);
        var selector = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), ColumnSpacing = 8, Children = { picker, path } };
        Grid.SetColumn(path, 1);
        editor.SetProjectSections(selector, sharedEditor);
        SettingsContent.Content = editor;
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
        var add = SettingsLayout.Action("AddProfile", IconGeometry.Add);
        var chevron = new LineIcon { Data = IconGeometry.ChevronDown, Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        if (add.Content is StackPanel addLabel)
        {
            addLabel.Children.Add(chevron);
        }
        var duplicate = LineIcon.CompactButton(IconGeometry.Copy, UiText.Get("DuplicateProfile"));
        var remove = LineIcon.CompactButton(IconGeometry.Trash, UiText.Get("RemoveProfile"));
        remove.Classes.Add("danger");
        var addMenu = new MenuFlyout();
        BackendKind[] kinds = [BackendKind.Claude, BackendKind.Codex, BackendKind.OpenAi];
        var actions = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = { add, duplicate, remove } };
        var navigation = new StackPanel { Spacing = 8, Children = { list, actions } };
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("240,*"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 14, RowSpacing = 16, Children = { navigation, editorHost }
        };
        Grid.SetColumn(editorHost, 1);
        layout.SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 620;
            layout.ColumnDefinitions[0].Width = compact ? GridLength.Star : new GridLength(240);
            layout.ColumnDefinitions[1].Width = compact ? new GridLength(0) : GridLength.Star;
            Grid.SetColumn(editorHost, compact ? 0 : 1);
            Grid.SetRow(editorHost, compact ? 1 : 0);
        };
        SettingsContent.Content = layout;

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
            var folder = project?.Root ?? WorkspacePaths.FallbackDirectory();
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
            Text = profile.DisplayName, FontWeight = Avalonia.Media.FontWeight.SemiBold, MaxWidth = 192,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var detail = profile.Kind == BackendKind.OpenAi && !string.IsNullOrWhiteSpace(profile.Endpoint)
            ? profile.Endpoint : BackendSettingsEditor.BackendName(profile.Kind);
        if (!string.IsNullOrWhiteSpace(profile.Model))
        {
            detail += " · " + profile.Model;
        }

        var description = Typography.Text(detail, "path");
        ToolTip.SetTip(description, detail);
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
        var project = Project;
        var root = project?.Root ?? WorkspacePaths.FallbackDirectory();
        var content = new StackPanel { Spacing = 22 };
        SettingsContent.Content = content;
        var configuration = await _configurations.LoadAsync(root, _lifetime.Token);
        if (!ReferenceEquals(SettingsContent.Content, content))
        {
            return;
        }

        var folder = project is null ? null : Path.Combine(root, ".parley");
        var panel = new ConfigurationPanel(folder, _configurations.GlobalFolder);
        var chat = Chat;
        var library = new ConfigurationLibrary(_configurations.GlobalFolder, _locks);
        var json = new TextBox { AcceptsReturn = true, MinHeight = 150, MaxHeight = 350, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "mono" } };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "settings-description" } };
        try
        {
            json.Text = await library.ReadServersAsync(_lifetime.Token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = UiText.Get("McpConfigurationInvalid");
        }

        if (!ReferenceEquals(SettingsContent.Content, content))
        {
            return;
        }

        void SyncServerSwitches() => panel.ShowDefaults(_workspace.DefaultsFor(_workspace.Find(root)).DisabledServers);
        var options = ConfigurationDefaults(configuration, project?.Root, SyncServerSwitches);
        var defaults = new ContentControl { Content = options.View, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var libraryEditor = new McpLibraryEditor(json, library);
        var librarySection = new Expander { Header = UiText.Get("EditMcpLibrary"), Content = libraryEditor };
        var savedJson = json.Text;
        var importServers = SettingsLayout.Action("ImportMcp", IconGeometry.Download);
        var reload = SettingsLayout.Action("ReloadMcpServers", IconGeometry.Reload);
        var add = SettingsLayout.Action("AddMcpServer", IconGeometry.Add);
        panel.ServerActions.Children.AddRange([importServers, reload, add]);
        panel.ServerTools.Children.Add(librarySection);
        add.Click += (_, _) => OpenServerEditor(null);
        panel.EditServerRequested += OpenServerEditor;
        panel.DefaultChanged += (name, enabled) => RunAsync(async () =>
        {
            string[] disabled = enabled ? [] : [name];
            _workspace = await _store.UpdateAsync(state => state.WithServerDefaults(root, [name], disabled), _lifetime.Token);
            SyncServerSwitches();
            var actual = !_workspace.DefaultsFor(_workspace.Find(root)).DisabledServers.Contains(name, StringComparer.Ordinal);
            options.Sync(name, actual);
        });
        if (chat is not null)
        {
            void Update(ProjectChat active) => panel.UpdateServers(active.McpStatuses);
            chat.Changed += Update;
            _closeSettingsContent = () => chat.Changed -= Update;
        }

        RenderServers(configuration);
        importServers.Click += (_, _) => RunAsync(async () =>
        {
            var current = await library.ReadServersAsync(_lifetime.Token);
            if (json.Text != current)
            {
                status.Text = UiText.Get("ImportDirty");
                ShowImportError("ImportDirty");
                return;
            }

            if (await ImportServersAsync(project?.Root))
            {
                json.Text = savedJson = await library.ReadServersAsync(_lifetime.Token);
                libraryEditor.Reload();
                await RefreshServersAsync();
            }
        });
        libraryEditor.Saved += (_, _) =>
        {
            savedJson = json.Text;
            RunAsync(RefreshServersAsync);
        };
        reload.Click += (_, _) => RunAsync(async () =>
        {
            if (json.Text == savedJson)
            {
                json.Text = savedJson = await library.ReadServersAsync(_lifetime.Token);
                libraryEditor.Reload();
            }

            await RefreshServersAsync();
        });
        var editor = new Expander { Header = UiText.Get("EditMcpJson"), IsExpanded = false };
        var save = DetailButton("Save", () => RunAsync(async () =>
        {
            try
            {
                library.SaveServers(json.Text ?? string.Empty);
                savedJson = json.Text;
                libraryEditor.Reload();
                await RefreshServersAsync();
            }
            catch (Exception error) when (error is IOException or ArgumentException or Newtonsoft.Json.JsonException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("McpLibraryInvalid");
            }
        }));
        editor.Content = new StackPanel { Spacing = 6, Children = { json, save } };
        panel.ServerTools.Children.Add(editor);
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
        panel.ServerTools.Children.Add(keychain);

        var skillEditor = new Expander { Header = UiText.Get("EditSkillLibrary"), IsExpanded = false };
        var name = new TextBox { PlaceholderText = UiText.Get("SkillName") };
        var instructions = new TextBox { PlaceholderText = UiText.Get("SkillInstructions"), AcceptsReturn = true, MinHeight = 100 };
        var source = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = UiText.Get("ChooseLibrarySkill") };
        void RefreshSkills()
        {
            try
            {
                var selected = source.SelectedItem as string;
                source.ItemsSource = library.SkillNames();
                source.SelectedItem = selected;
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
                if (Equals(source.SelectedItem, selected))
                {
                    name.Text = selected;
                    instructions.Text = markdown;
                }
            });
        };
        RefreshSkills();
        var newSkill = SettingsLayout.Action("NewLibrarySkill", IconGeometry.Add);
        newSkill.Click += (_, _) =>
        {
            skillEditor.IsExpanded = true;
            source.SelectedIndex = -1;
            name.Text = null;
            instructions.Text = null;
            name.Focus();
        };
        var import = SettingsLayout.Action("ImportSkill", IconGeometry.FolderOpen);
        import.Click += (_, _) => RunAsync(async () =>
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
                skillEditor.IsExpanded = true;
                source.SelectedItem = imported;
                status.Text = UiText.Get("FormSaved");
                await RefreshSkillRowsAsync();
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillImportFailed");
            }
        });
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
                await RefreshSkillRowsAsync();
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
            await RefreshSkillRowsAsync();
        }));
        remove.Classes.Add("danger");
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { saveSkill, remove } };
        skillEditor.Content = new StackPanel { Spacing = 6, Children = { source, name, instructions, actions } };
        panel.SkillActions.Children.AddRange([import, newSkill]);
        panel.SkillTools.Children.Add(skillEditor);
        panel.EditSkillRequested += skill =>
        {
            skillEditor.IsExpanded = true;
            source.SelectedItem = skill;
        };
        RenderSkills(configuration);
        content.Children.AddRange([panel, CreateRoleSettings(), defaults, status]);

        void OpenServerEditor(string? server)
        {
            librarySection.IsExpanded = true;
            libraryEditor.Edit(server);
        }

        void RenderServers(ProjectConfiguration current)
        {
            SyncServerSwitches();
            var editable = McpServerDocument.Names(savedJson);
            panel.RenderServers(current, editable);
            panel.UpdateServers(chat?.McpStatuses);
        }

        void RenderSkills(ProjectConfiguration current)
        {
            var editable = source.ItemsSource as IReadOnlyList<string> ?? [];
            panel.RenderSkills(current, editable);
        }

        async Task RefreshSkillRowsAsync()
        {
            await RefreshChatSkillsAsync();
            var current = await _configurations.LoadAsync(root, _lifetime.Token);
            RenderSkills(current);
        }

        async Task RefreshServersAsync()
        {
            var current = await RefreshMcpConfigurationsAsync(root);
            var draft = options.Skills.Text;
            options = ConfigurationDefaults(current, project?.Root, SyncServerSwitches);
            options.Skills.Text = draft;
            defaults.Content = options.View;
            RenderServers(current);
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

    private (Control View, TextBox Skills, Action<string, bool> Sync) ConfigurationDefaults(
        ProjectConfiguration configuration, string? root, Action refreshServers)
    {
        var defaults = _workspace.DefaultsFor(root is null ? null : _workspace.Find(root));
        var servers = configuration.Servers.Select(name => new CheckBox
        {
            Content = name, IsChecked = !defaults.DisabledServers.Contains(name, StringComparer.Ordinal)
        }).ToArray();
        var summary = SettingsLayout.Text(string.Empty, "settings-description");
        var label = SettingsLayout.Text(UiText.Get("DefaultMcpServers"), "strong");
        var labels = new StackPanel { Spacing = 3, Children = { label, summary } };
        var choices = new StackPanel { Spacing = 4, MaxHeight = 240 };
        var choicesScroll = new ScrollViewer { Content = choices, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var choose = new Button
        {
            Content = UiText.Get("ChooseMcpDefaults"), IsEnabled = servers.Length > 0, Classes = { "small" },
            Flyout = new Flyout { Content = choicesScroll }
        };
        for (var index = 0; index < servers.Length; index++)
        {
            var server = servers[index];
            choices.Children.Add(server);
            server.IsCheckedChanged += (_, _) => ShowEnabledNames();
        }

        ShowEnabledNames();
        var serverRow = SettingsLayout.Row(labels, choose);
        var labelText = UiText.Get("AutoRunSkillsHeading");
        var skills = new TextBox
        {
            Text = string.Join('\n', defaults.AutoSkills), AcceptsReturn = true, MinHeight = 62, MaxHeight = 180, Classes = { "mono" }
        };
        Avalonia.Automation.AutomationProperties.SetName(skills, labelText);
        var heading = SettingsLayout.Text(labelText, "strong");
        var hint = SettingsLayout.Text(UiText.Get("NewChatDefaultsOnePerLine"), "settings-description");
        var skillsContent = new StackPanel { Spacing = 6, Children = { heading, hint, skills } };
        var skillsRow = new Grid { Classes = { "settings-row" }, Children = { skillsContent } };
        var message = SettingsLayout.Text(string.Empty, "settings-description");
        var save = DetailButton("Save", () => RunAsync(async () =>
        {
            var configured = configuration.Servers;
            var flags = servers.Where(item => item.IsChecked != true).Select(item => (string)item.Content!).ToArray();
            var invocations = (skills.Text ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(invocation => invocation.TrimStart('/').TrimStart()).Where(invocation => invocation.Length > 0)
                .GroupBy(AutoSkillQueue.SkillName, StringComparer.Ordinal).Select(group => group.Last()).ToArray();
            _workspace = await _store.UpdateAsync(state =>
            {
                var updated = state.WithServerDefaults(root ?? string.Empty, configured, flags);
                return updated with { DefaultChatOptions = updated.DefaultChatOptions with { AutoSkills = invocations } };
            }, _lifetime.Token);
            refreshServers();
            message.Text = UiText.Get("FormSaved");
        }));
        save.Classes.Add("primary");
        var actions = SettingsLayout.Header(message, save);
        save.HorizontalAlignment = HorizontalAlignment.Right;
        var list = SettingsLayout.List(serverRow, skillsRow);
        var section = SettingsLayout.Section("NewChatDefaults", list, actions);
        return (section, skills, Sync);

        void ShowEnabledNames()
        {
            var enabled = servers.Where(server => server.IsChecked == true).Select(server => (string)server.Content!);
            var names = string.Join(", ", enabled);
            summary.Text = names.Length > 0 ? names : UiText.Get("NoEnabledMcpServers");
        }

        void Sync(string name, bool enabled)
        {
            var server = Array.Find(servers, server => Equals(server.Content, name));
            if (server is not null)
            {
                server.IsChecked = enabled;
            }
        }
    }

    private void ShowUpdates()
    {
        var update = _preparedUpdate;
        var checking = !_updateCheck.IsCompleted;
        var heading = update is null ? UiText.Get(checking ? "UpdatesChecking" : _updateCheckFailed ? "UpdatesCheckFailed" : "UpdatesCurrent")
            : UiText.Format("UpdateReadyHeading", update.Version);
        var title = SettingsLayout.Text(heading, "strong");
        var detail = SettingsLayout.Text(string.Empty, "settings-description");
        if (update is not null)
        {
            detail.Text = UiText.Get("UpdatesDownloaded");
        }
        else if (_updates is null)
        {
            detail.Text = UiText.Get("UpdatesUnavailable");
        }

        detail.IsVisible = !string.IsNullOrEmpty(detail.Text);
        var labels = new StackPanel { Spacing = 3, Children = { title, detail } };
        var glyph = new LineIcon
        {
            Data = IconGeometry.Download, Width = 16, Height = 16, Classes = { update is null ? "muted" : "success" }
        };
        var icon = new Border
        {
            Child = glyph, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center,
            Classes = { "dialog-icon", update is null ? "neutral" : "success" }
        };
        var bannerText = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { icon, labels } };
        Grid.SetColumn(labels, 1);
        var check = DetailButton("CheckUpdates", () => RunAsync(async () =>
        {
            if (_updateCheck.IsCompleted)
            {
                _updateCheck = PrepareUpdateAsync();
                ShowUpdates();
                await _updateCheck;
            }
        }));
        check.IsEnabled = _updates is not null && !checking;
        check.IsVisible = update is null;
        var restart = DetailButton("RestartToUpdate", RestartForUpdate);
        restart.Classes.Add("primary");
        restart.IsVisible = update is not null;
        _settingsRestartUpdate = restart;
        UpdateRestartAvailability();
        var notes = DetailButton("WhatsNew", ShowWhatsNew);
        notes.IsVisible = update is { NotesMarkdown.Length: > 0 };
        var updateActions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { check, notes, restart } };
        var bannerContent = SettingsLayout.Header(bannerText, updateActions);
        var banner = new Border { Child = bannerContent, Padding = new Thickness(14), Classes = { "settings-list" } };

        var selected = _workspace.Preferences.UpdateChannel == DesktopUpdateChannel.None
            ? _updates?.Channel ?? DesktopUpdateChannel.Stable : _workspace.Preferences.UpdateChannel;
        var channel = new ComboBox
        {
            ItemsSource = new[] { UiText.Get("StableUpdateChannel"), UiText.Get("PreviewUpdateChannel") },
            SelectedIndex = selected == DesktopUpdateChannel.Preview ? 1 : 0, Width = 160
        };
        var automatic = new ToggleSwitch
        {
            IsChecked = _workspace.Preferences.DownloadUpdatesAutomatically, OnContent = null, OffContent = null, MinWidth = 0
        };
        var channelText = UiText.Get("UpdateChannel");
        var autoText = UiText.Get("DownloadUpdatesAutomatically");
        Avalonia.Automation.AutomationProperties.SetName(channel, channelText);
        Avalonia.Automation.AutomationProperties.SetName(automatic, autoText);
        channel.SelectionChanged += (_, _) => SaveUpdatePreferences();
        automatic.IsCheckedChanged += (_, _) => SaveUpdatePreferences();
        UpdateDescription();
        var channelLabel = SettingsLayout.Text(channelText, "strong");
        var channelHint = SettingsLayout.Text(UiText.Get("UpdatePreferencesHint"), "settings-description");
        var channelLabels = new StackPanel { Spacing = 3, Children = { channelLabel, channelHint } };
        var channelRow = SettingsLayout.Row(channelLabels, channel);
        var autoLabel = SettingsLayout.Text(autoText, "strong");
        var automaticRow = SettingsLayout.Row(autoLabel, automatic);
        var list = SettingsLayout.List(channelRow, automaticRow);
        var description = SettingsLayout.Text(UiText.Get("PreviewChatHint"), "settings-description");
        var preview = SettingsLayout.Action("PreviewChat", IconGeometry.Sparkles);
        preview.HorizontalAlignment = HorizontalAlignment.Left;
        preview.Click += (_, _) => ShowPreview();
        var section = SettingsLayout.Section("PreviewChat", description, preview);
        SettingsContent.Content = new StackPanel { Spacing = 22, Children = { banner, list, section } };

        void UpdateDescription()
        {
            SettingsDescription.Text = UiText.Format("SettingsUpdatesDescription", AppStatusBar.VersionLabel, channel.SelectedItem ?? UiText.Get("StableUpdateChannel"));
            SettingsDescription.IsVisible = true;
        }

        void SaveUpdatePreferences()
        {
            UpdateDescription();
            var preference = channel.SelectedIndex == 1 ? DesktopUpdateChannel.Preview : DesktopUpdateChannel.Stable;
            var download = automatic.IsChecked == true;
            RunAsync(async () =>
            {
                _workspace = await _store.UpdateAsync(state => state with
                {
                    Preferences = state.Preferences with { UpdateChannel = preference, DownloadUpdatesAutomatically = download }
                }, _lifetime.Token);
            });
        }
    }
}
