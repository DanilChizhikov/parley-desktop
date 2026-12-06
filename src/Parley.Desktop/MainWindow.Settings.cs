using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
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
        var editor = new PreferencesEditor(_workspace.Preferences, appearance);
        editor.Saved += preferences => RunAsync(async () =>
        {
            _workspace = await _store.UpdateAsync(state => state with
            {
                Preferences = appearance
                    ? state.Preferences with { Theme = preferences.Theme }
                    : state.Preferences with { AutoMerge = preferences.AutoMerge, UseWorktrees = preferences.UseWorktrees }
            }, _lifetime.Token);
            DesktopThemes.Apply(_workspace.Preferences.Theme);
        });
        SettingsContent.Content = editor;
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

        var libraryEditor = new McpLibraryEditor(json, library);
        content.Children.Add(new Expander { Header = UiText.Get("EditMcpLibrary"), Content = libraryEditor });
        var editor = new Expander { Header = UiText.Get("EditMcpJson"), IsExpanded = false };
        var save = DetailButton("Save", () =>
        {
            try
            {
                library.SaveServers(json.Text ?? string.Empty);
                status.Text = UiText.Get("FormSaved");
            }
            catch (Exception error) when (error is IOException or ArgumentException or Newtonsoft.Json.JsonException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("McpLibraryInvalid");
            }
        });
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
        var import = DetailButton("ImportSkill", () => RunAsync(async () =>
        {
            var options = new FilePickerOpenOptions { Title = UiText.Get("ImportSkill") };
            var files = await StorageProvider.OpenFilePickerAsync(options);
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path)
            {
                return;
            }

            try
            {
                var bytes = await Infrastructure.RegularFileRead.ReadAsync(path, 150_000, _lifetime.Token) ?? throw new IOException();
                var markdown = System.Text.Encoding.UTF8.GetString(bytes);
                name.Text = Path.GetFileName(Path.GetDirectoryName(path));
                instructions.Text = markdown;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillLibraryInvalid");
            }
        }));
        var saveSkill = DetailButton("Save", () =>
        {
            try
            {
                var skill = name.Text?.Trim() ?? string.Empty;
                var body = instructions.Text ?? string.Empty;
                var markdown = body.StartsWith("---", StringComparison.Ordinal)
                    ? body : $"---\nname: {skill}\ndescription: {skill}\n---\n{body}";
                library.SaveSkill(skill, markdown);
                status.Text = UiText.Get("FormSaved");
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                status.Text = UiText.Get("SkillLibraryInvalid");
            }
        });
        var actions = new WrapPanel { ItemSpacing = 6, Children = { import, saveSkill } };
        skillEditor.Content = new StackPanel { Spacing = 6, Children = { name, instructions, actions } };
        content.Children.Add(skillEditor);
        content.Children.Add(status);
        SettingsContent.Content = content;
    }

    private void ShowUpdates()
    {
        var button = new Button { Content = UpdateButton.Content };
        button.Click += (_, _) => RestartForUpdate();
        var status = new TextBlock { Text = UiText.Get("UpdatesCurrent") };
        button.IsVisible = _preparedUpdate is not null;
        status.IsVisible = !button.IsVisible;
        var preview = DetailButton("PreviewChat", ShowPreview);
        SettingsContent.Content = new StackPanel { Spacing = 8, Children = { status, button, preview } };
    }

    private void ShowPreview()
    {
        var demo = new ChatTranscript();
        var turn = Guid.NewGuid();
        demo.BeginTurn(turn, "Show the project status and summarize the changes.");
        demo.Publish(new BackendEventReceived(turn, new ReasoningDelta("Checking the project layout.")));
        demo.Publish(new BackendEventReceived(turn, new ToolStarted(new ToolCall("preview", "read_file", "{\"path\":\"README.md\"}"))));
        demo.Publish(new BackendEventReceived(turn, new ToolCompleted("preview", "The README describes the workspace.", false)));
        demo.Publish(new BackendEventReceived(turn, new TextDelta("## Project status\n\n- [x] Read the README\n- [ ] Run the build\n\n```diff\n+ Working tree ready\n```")));
        var content = new StackPanel { Spacing = 12 };
        for (var index = 0; index < demo.Lines.Count; index++)
        {
            content.Children.Add(new ChatMessageView(demo.Lines[index]));
        }

        SettingsSectionHeading.Text = UiText.Get("PreviewChat");
        SettingsContent.Content = content;
    }
}
