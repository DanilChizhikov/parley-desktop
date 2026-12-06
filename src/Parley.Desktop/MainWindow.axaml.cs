using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Files;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Updates;
using Parley.Desktop.Workspace;
using Velopack;

namespace Parley.Desktop;

public sealed partial class MainWindow : Window
{
    private static readonly PermissionMode[] Modes = [PermissionMode.Manual, PermissionMode.AcceptEdits, PermissionMode.Plan];
    private static readonly PermissionMode[] WorktreeModes = [.. Modes, PermissionMode.BypassPermissions];

    private readonly CancellationTokenSource _lifetime = new();
    private readonly ProjectChatCache _chats = new();
    private readonly Dictionary<Guid, string> _drafts = [];
    private readonly Dictionary<string, ProjectNavigationRow> _rows = new(WorkspacePaths.Comparer);
    private readonly OperatingSystemSessionFileLocks _locks = new();
    private readonly WorkspaceStore _store;
    private readonly HttpClient _http;
    private readonly BackendFactory _backend;
    private readonly BackendSettings _settings;
    private readonly ProjectConfigurations _configurations;
    private readonly GitWorktrees _worktrees;
    private readonly WorktreeMerge _merge;
    private readonly InstalledUpdates? _updates = InstalledUpdates.Create();
    private WorkspaceState _workspace = new();
    private ChatTranscript? _shownTranscript;
    private ProjectChat? _shownChat;
    private string? _shownProject;
    private Guid? _shownSession;
    private PermissionMode[]? _shownModes;
    private PendingApproval? _shownApproval;
    private TextBlock? _lastMessage;
    private Task _selectionLoad = Task.CompletedTask;
    private Task _updateCheck = Task.CompletedTask;
    private CancellationTokenSource? _selectionCancellation;
    private VelopackAsset? _preparedUpdate;
    private int _shownLines;
    private bool _transcriptRenderQueued;
    private bool _restartAfterUpdate;
    private bool _working;
    private bool _rendering;
    private bool _closing;
    private bool _closed;

    private WorkspaceProject? Project => _workspace.SelectedProject is { } root ? _workspace.Find(root) : null;
    private ProjectChat? Chat => Project is { SelectedSession: { } id } project &&
        _chats.Find(project.Root) is { } chat && chat.Session.Id == id ? chat : null;
    private bool IsOpeningChat => _selectionCancellation is not null && Project?.SelectedSession is not null && Chat is null;

    public MainWindow() : this(WorkspacePaths.SettingsDirectory())
    {
    }

    internal MainWindow(string directory)
    {
        InitializeComponent();
        _store = new WorkspaceStore(directory, _locks);
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var processes = new DesktopProcessRunner();
        _worktrees = new GitWorktrees(processes, _locks);
        var git = _worktrees.Commands;
        _merge = new WorktreeMerge(git, _worktrees, _locks);
        var secrets = OsSecretStore.Create(processes);
        _backend = new BackendFactory(processes, _http, secrets);
        _settings = new BackendSettings(secrets);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var global = Path.Combine(home, ".parley");
        var transports = new McpTransportFactory(processes, _http);
        _configurations = new ProjectConfigurations(global, secrets, transports);
        Localize();
        ProjectRows.IsEnabled = false;
        Opened += OnOpened;
        Closing += OnClosing;
        AddProjectButton.Click += (_, _) => RunAsync(AddProjectAsync);
        EmptyWorkspaceAction.Click += (_, _) => RunAsync(AddProjectAsync);
        PaletteButton.Click += (_, _) => RunAsync(() => ShowPaletteAsync(projectsOnly: false));
        ConfigurationButton.Click += (_, _) => RunAsync(ShowConfigurationAsync);
        SettingsButton.Click += (_, _) => RunAsync(EditSettingsAsync);
        PreferencesButton.Click += (_, _) => RunAsync(EditPreferencesAsync);
        UpdateButton.Click += (_, _) => RestartForUpdate();
        NewChatButton.Click += (_, _) => RunAsync(NewSessionAsync);
        EmptyChatAction.Click += (_, _) => RunAsync(NewSessionAsync);
        ProjectPane.SelectionChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Source, ProjectPane))
            {
                UpdateNewChatActions();
            }
        };
        OpenWorktreeButton.Click += (_, _) => RunAsync(OpenWorktreeAsync);
        ReviewWorktreeButton.Click += (_, _) => RunAsync(ReviewWorktreeAsync);
        RemoveWorktreeButton.Click += (_, _) => RunAsync(RemoveWorktreeAsync);
        ModePicker.SelectionChanged += OnModeChanged;
        AutoMergePicker.SelectionChanged += OnAutoMergeChanged;
        SendButton.Click += (_, _) => RunAsync(SendAsync);
        CancelTurnButton.Click += (_, _) => Chat?.Cancel(false);
        ForceStopButton.Click += (_, _) => Chat?.Cancel(true);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        RenderWorkspace();
    }

    private void Localize()
    {
        Title = UiText.Get("AppTitle");
        WorkspaceHeading.Text = UiText.Get("AppName");
        ProjectsHeading.Text = UiText.Get("Projects");
        var addProject = UiText.Get("AddProject");
        EmptyWorkspaceAction.Content = addProject;
        ToolTip.SetTip(AddProjectButton, addProject);
        AutomationProperties.SetName(AddProjectButton, addProject);
        PaletteLabel.Text = UiText.Get("SearchWorkspace");
        PaletteShortcutLabel.Text = UiText.Get(OperatingSystem.IsMacOS() ? "PaletteShortcutMac" : "PaletteShortcut");
        AutomationProperties.SetName(PaletteButton, UiText.Get("CommandPalette"));
        ToolTip.SetTip(PaletteButton, PaletteShortcutLabel.Text);
        var projectActions = UiText.Get("ProjectActions");
        ToolTip.SetTip(ProjectActionsButton, projectActions);
        AutomationProperties.SetName(ProjectActionsButton, projectActions);
        SettingsButton.Header = UiText.Get("BackendSettings");
        PreferencesButton.Content = UiText.Get("Preferences");
        ConfigurationButton.Header = UiText.Get("ProjectConfiguration");
        var newChat = UiText.Get("NewChat");
        NewChatButton.Content = newChat;
        EmptyChatAction.Content = newChat;
        ChatTab.Header = UiText.Get("ChatTab");
        FilesTab.Header = UiText.Get("FilesTab");
        EmptyState.Text = UiText.Get("EmptyWorkspace");
        EmptyChat.Text = UiText.Get("EmptyProject");
        OpenWorktreeButton.Content = UiText.Get("OpenFolder");
        ReviewWorktreeButton.Content = UiText.Get("ReviewWorktree");
        AutoMergeLabel.Text = UiText.Get("AutoMergeLabel");
        RemoveWorktreeButton.Content = UiText.Get("RemoveWorktree");
        SendButton.Content = UiText.Get("Send");
        CancelTurnButton.Content = UiText.Get("CancelAction");
        ForceStopButton.Content = UiText.Get("ForceStop");
        PromptInput.PlaceholderText = UiText.Get("Prompt");
        ToolTip.SetTip(ModePicker, UiText.Get("ModeHelp"));
        AutomationProperties.SetName(ModePicker, UiText.Get("Permissions"));
        AutomationProperties.SetName(AutoMergePicker, AutoMergeLabel.Text);
        AutomationProperties.SetName(PromptInput, UiText.Get("Prompt"));
    }

    private void OnOpened(object? sender, EventArgs args) => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        _workspace = await _store.ReadAsync(_lifetime.Token);
        DesktopThemes.Apply(_workspace.Preferences.Theme);
        RestoreSelectedChat();
        _updateCheck = PrepareUpdateAsync();
    }

    private async Task PrepareUpdateAsync()
    {
        if (_updates is null)
        {
            return;
        }

        var token = _lifetime.Token;
        try
        {
            _preparedUpdate = await Task.Run(() => _updates.DownloadAsync(token), token);
            if (!_closing && _preparedUpdate is { } update)
            {
                UpdateButton.Content = UiText.Format("RestartForUpdate", update.Version);
                UpdateButton.IsVisible = true;
                UpdateRestartAvailability();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Parley Desktop update check failed: {error.Message}");
        }
    }

    private void RestartForUpdate()
    {
        if (_working || _closing || _preparedUpdate is null || _chats.Values.Any(chat => chat.IsRunning))
        {
            return;
        }

        _restartAfterUpdate = true;
        Close();
    }

    private void UpdateRestartAvailability() =>
        UpdateButton.IsEnabled = UpdateButton.IsVisible && !_working && !_chats.Values.Any(chat => chat.IsRunning);

    private async Task AddProjectAsync()
    {
        var options = new FolderPickerOpenOptions { Title = UiText.Get("ChooseProject"), AllowMultiple = false };
        var folders = await StorageProvider.OpenFolderPickerAsync(options);
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        var root = WorkspacePaths.Normalize(path);
        if (_workspace.Find(root) is { } existing)
        {
            await SelectProjectAsync(existing.Root);
            return;
        }

        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException();
        }

        var initial = new BackendProfile(BackendKind.None);
        var project = new WorkspaceProject(root, initial);
        var dialog = new BackendSettingsDialog(_settings, project);
        var profile = await dialog.ShowDialog<BackendProfile?>(this);
        if (profile is null || !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        project = project with { Profile = profile };
        _workspace = await _store.UpdateAsync(state =>
        {
            var added = state.Find(root) is null ? state.Put(project) : state;
            return added with { SelectedProject = root };
        }, _lifetime.Token);
        RestoreSelectedChat();
    }

    private async Task EditSettingsAsync()
    {
        if (Project is not { } project || IsOpeningChat || Chat is { IsRunning: true })
        {
            return;
        }

        var dialog = new BackendSettingsDialog(_settings, project);
        var profile = await dialog.ShowDialog<BackendProfile?>(this);
        if (profile is not null)
        {
            await UpdateProjectAsync(project.Root, current => current.ChangeProfile(profile));
            if (Project is { } changed && Chat is { } chat)
            {
                var active = changed.Sessions.FirstOrDefault(session => session.Id == chat.Session.Id);
                if (active is not null)
                {
                    await chat.ReloadProfileAsync(active.Profile);
                }
            }
        }
    }

    private async Task SelectProjectAsync(string root)
    {
        if (WorkspacePaths.Equal(_workspace.SelectedProject, root) || !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        _workspace = await _store.UpdateAsync(state => state with { SelectedProject = root }, _lifetime.Token);
        RestoreSelectedChat();
    }

    private async Task EditPreferencesAsync()
    {
        var dialog = new PreferencesDialog(_workspace.Preferences);
        var preferences = await dialog.ShowDialog<WorkspacePreferences?>(this);
        if (preferences is null)
        {
            return;
        }

        _workspace = await _store.UpdateAsync(state => state with { Preferences = preferences }, _lifetime.Token);
        DesktopThemes.Apply(preferences.Theme);
    }

    private async Task RemoveProjectAsync(string root)
    {
        if (_chats.Find(root) is { IsRunning: true } ||
            WorkspacePaths.Equal(_workspace.SelectedProject, root) && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var previous = _workspace.SelectedProject;
        var removedProject = _workspace.Find(root);
        _workspace = await _store.UpdateAsync(state => state.Remove(root), _lifetime.Token);
        if (previous is not null && _workspace.Find(previous) is not null)
        {
            _workspace = _workspace with { SelectedProject = previous };
        }

        var selectionChanged = !WorkspacePaths.Equal(previous, _workspace.SelectedProject);
        if (selectionChanged)
        {
            _selectionCancellation?.Cancel();
        }

        if (_chats.Remove(root) is { } removed)
        {
            removed.Changed -= OnChatChanged;
            await removed.DisposeAsync();
        }

        if (removedProject is not null)
        {
            for (var index = 0; index < removedProject.Sessions.Count; index++)
            {
                _drafts.Remove(removedProject.Sessions[index].Id);
            }
        }

        if (selectionChanged)
        {
            RestoreSelectedChat();
        }
    }

    private async Task NewSessionAsync()
    {
        if (Project is not { } project || IsOpeningChat || Chat is { IsRunning: true } or { IsWritable: false } ||
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var persistence = new ChatPersistence(project.Root, _locks, _worktrees);
        var configuration = await _configurations.LoadAsync(project.Root, _lifetime.Token);
        var isolation = (configuration.Skills, !_workspace.Preferences.UseWorktrees);
        var saved = await persistence.CreateAsync(project.Profile, _lifetime.Token, isolation);
        await UpdateProjectAsync(project.Root, current => current with
        {
            Sessions = current.Sessions.Append(saved).ToArray(),
            SelectedSession = saved.Id
        });
        RestoreSelectedChat(configuration);
        ProjectPane.SelectedItem = ChatTab;
    }

    private void RestoreSelectedChat(ProjectConfiguration? configuration = null)
    {
        _selectionCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _selectionCancellation = cancellation;
        var selection = (Project, configuration);
        _selectionLoad = RestoreChatAfterAsync(_selectionLoad, selection, cancellation);
    }

    private async Task RestoreChatAfterAsync(Task previous,
        (WorkspaceProject? Project, ProjectConfiguration? Configuration) selection, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            await previous;
            token.ThrowIfCancellationRequested();
            var project = selection.Project;
            if (project?.SelectedSession is { } id && project.Sessions.FirstOrDefault(session => session.Id == id) is { } saved)
            {
                await OpenSelectedChatAsync((project.Root, saved, selection.Configuration), token);
            }

            await TrimChatsAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
        finally
        {
            if (ReferenceEquals(_selectionCancellation, cancellation))
            {
                _selectionCancellation = null;
                if (!_closing)
                {
                    RenderChat();
                }
            }

            cancellation.Dispose();
        }
    }

    private async Task OpenSelectedChatAsync(
        (string Root, SavedSession Saved, ProjectConfiguration? Configuration) selection, CancellationToken token)
    {
        var (root, saved, _) = selection;
        if (_chats.Find(root) is { } existing)
        {
            if (existing.Session.Id == saved.Id || existing.IsRunning)
            {
                _chats.Touch(root);
                return;
            }

            _chats.Remove(root);
            await RetireChatAsync(existing);
        }

        var chat = await Task.Run(() => ReadChatAsync(selection, token), token);
        if (token.IsCancellationRequested)
        {
            await chat.DisposeAsync();
            token.ThrowIfCancellationRequested();
        }

        if (_drafts.Remove(saved.Id, out var draft))
        {
            chat.Draft = draft;
        }

        _chats.Add(chat);
        chat.Changed += OnChatChanged;
    }

    private async Task<ProjectChat> ReadChatAsync(
        (string Root, SavedSession Saved, ProjectConfiguration? Configuration) selection, CancellationToken token)
    {
        var (root, saved, configuration) = selection;
        configuration ??= await _configurations.LoadAsync(root, token);
        var persistence = new ChatPersistence(root, _locks, _worktrees);
        var access = await persistence.AcquireAsync(saved, token);
        var context = (root, saved, persistence);
        var runtime = ((Func<BackendProfile, IAgentBackend>)_backend.Create, _configurations, configuration);
        var chat = new ProjectChat(context, access, runtime);
        try
        {
            await chat.RefreshWorktreeAsync(token);
            await chat.RefreshHistoryAsync(token);
            return chat;
        }
        catch
        {
            await chat.DisposeAsync();
            throw;
        }
    }

    private Task RetireChatAsync(ProjectChat chat)
    {
        chat.Changed -= OnChatChanged;
        var draft = ReferenceEquals(chat, _shownChat) ? PromptInput.Text : chat.Draft;
        if (!string.IsNullOrEmpty(draft))
        {
            _drafts[chat.Session.Id] = draft;
        }

        return chat.DisposeAsync().AsTask();
    }

    private async Task TrimChatsAsync()
    {
        var evicted = _chats.TakeEvictions(_workspace.SelectedProject);
        var disposals = evicted.Select(RetireChatAsync);
        await Task.WhenAll(disposals);
        if (!_closing)
        {
            for (var index = 0; index < evicted.Count; index++)
            {
                var chat = evicted[index];
                OnChatChanged(chat, trim: false);
            }
        }
    }

    private async Task TrimAfterAsync(Task previous)
    {
        await previous;
        if (_closing)
        {
            return;
        }

        try
        {
            await TrimChatsAsync();
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
    }

    private async Task UpdateProjectAsync(string root, Func<WorkspaceProject, WorkspaceProject> update)
    {
        var selected = _workspace.SelectedProject;
        var updated = await _store.UpdateAsync(state =>
        {
            var current = state.Find(root);
            return current is null ? state : state.Put(update(current));
        }, _lifetime.Token);
        _workspace = updated with { SelectedProject = selected };
    }

    private async Task SelectSessionAsync(string root, Guid id)
    {
        var active = _chats.Find(root);
        if (active is { IsRunning: true } && active.Session.Id != id ||
            _workspace.Find(root)?.Sessions.Any(session => session.Id == id) != true)
        {
            return;
        }

        if ((!WorkspacePaths.Equal(_workspace.SelectedProject, root) || Project?.SelectedSession != id) &&
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        _workspace = await _store.UpdateAsync(state =>
        {
            var project = state.Find(root);
            return project?.Sessions.Any(session => session.Id == id) == true
                ? state.Put(project with { SelectedSession = id }) with { SelectedProject = root }
                : state;
        }, _lifetime.Token);
        RestoreSelectedChat();
        ProjectPane.SelectedItem = ChatTab;
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs args)
    {
        var index = ModePicker.SelectedIndex;
        if (!_rendering && !_working && _shownModes is { } modes && index >= 0 && index < modes.Length)
        {
            ChangeMode(modes[index]);
        }
    }

    private void OnAutoMergeChanged(object? sender, SelectionChangedEventArgs args)
    {
        var index = AutoMergePicker.SelectedIndex;
        if (_rendering || _working || index < 0 || Chat is not { CanSend: true, IsRunning: false } chat ||
            (AutoMergeMode)index == chat.Session.AutoMerge)
        {
            return;
        }

        var selected = (AutoMergeMode)index;
        RunAsync(async () =>
        {
            await chat.EnsureWritableAsync(_lifetime.Token);
            await UpdateProjectAsync(chat.Root, project =>
            {
                var sessions = project.Sessions.Select(session => session.Id == chat.Session.Id
                    ? session with { AutoMerge = selected } : session);
                return project with { Sessions = sessions.ToArray() };
            });
            chat.SetAutoMerge(selected);
        });
    }

    private void OnShortcut(object? sender, KeyEventArgs args)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (args.Key == Key.K && (args.KeyModifiers == primary || args.KeyModifiers == (primary | KeyModifiers.Shift)))
        {
            var projectsOnly = args.KeyModifiers.HasFlag(KeyModifiers.Shift);
            RunAsync(() => ShowPaletteAsync(projectsOnly));
            args.Handled = true;
        }
        else if (args.Key == Key.N && args.KeyModifiers == primary)
        {
            RunAsync(NewSessionAsync);
            args.Handled = true;
        }
        else if (args.Key == Key.Tab && args.KeyModifiers == KeyModifiers.Shift &&
            !_working && ReferenceEquals(ProjectPane.SelectedItem, ChatTab) &&
            Chat is { CanSend: true, IsRunning: false } chat)
        {
            var modes = chat.WorktreeAvailable ? WorktreeModes : Modes;
            var current = Array.IndexOf(modes, chat.Session.Mode);
            var next = modes[(current + 1) % modes.Length];
            ChangeMode(next);
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && (args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta) &&
            PromptInput.IsFocused)
        {
            RunAsync(SendAsync);
            args.Handled = true;
        }
    }

    private async Task ShowPaletteAsync(bool projectsOnly)
    {
        var canCreate = Project is not null && !IsOpeningChat && Chat is not ({ IsRunning: true } or { IsWritable: false });
        var index = new CommandPaletteIndex(_workspace, ActiveSession, (projectsOnly, canCreate));
        var dialog = new CommandPaletteDialog(index, projectsOnly);
        var choice = await dialog.ShowDialog<CommandPaletteItem?>(this);
        if (choice is null)
        {
            return;
        }

        if (choice.Project is not { } root)
        {
            await NewSessionAsync();
        }
        else if (choice.Session is { } id)
        {
            await SelectSessionAsync(root, id);
        }
        else
        {
            await SelectProjectAsync(root);
        }
    }

    private (Guid Id, ProjectStatus Status)? ActiveSession(string root) =>
        _chats.Find(root) is { } chat ? (chat.Session.Id, chat.Status) : null;

    private void ChangeMode(PermissionMode mode)
    {
        if (Chat is not { CanSend: true, IsRunning: false } chat || chat.Session.Mode == mode)
        {
            return;
        }

        RunAsync(async () =>
        {
            if (mode == PermissionMode.BypassPermissions)
            {
                var title = UiText.Get("ModeBypassPermissions");
                var message = UiText.Get("BypassPermissionsConfirmation");
                var action = UiText.Get("Approve");
                var cancel = UiText.Get("CancelAction");
                var choice = await ChoiceDialog.ShowAsync(this, (title, message), action, cancel);
                if (choice != 0 || !await chat.RefreshWorktreeAsync(_lifetime.Token))
                {
                    return;
                }
            }

            await UpdateProjectAsync(chat.Root, project =>
            {
                var sessions = project.Sessions.Select(session => session.Id == chat.Session.Id ? session with { Mode = mode } : session);
                return project with { Sessions = sessions.ToArray() };
            });
            chat.SetMode(mode);
        });
    }

    private async Task OpenWorktreeAsync()
    {
        if (Chat is { WorktreeAvailable: true } chat && await chat.RefreshWorktreeAsync(_lifetime.Token))
        {
            var folder = new DirectoryInfo(chat.WorkingDirectory);
            if (!await Launcher.LaunchDirectoryInfoAsync(folder))
            {
                throw new AgentBackendException("worktree_open_failed", "The worktree could not be opened.");
            }
        }
    }

    private async Task RemoveWorktreeAsync()
    {
        if (Chat is not { WorktreeAvailable: true, IsWritable: true, IsRunning: false } chat)
        {
            return;
        }

        var title = UiText.Get("RemoveWorktree");
        var message = UiText.Format("RemoveWorktreeConfirmation", chat.WorkingDirectory);
        var cancel = UiText.Get("CancelAction");
        var choice = await ChoiceDialog.ShowAsync(this, (title, message), title, cancel);
        if (choice == 0 && await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            await chat.RemoveWorktreeAsync(_lifetime.Token);
        }
    }

    private async Task ReviewWorktreeAsync()
    {
        if (Chat is not { WorktreeAvailable: true, IsRunning: false } chat ||
            FilePane.IsDirty && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var session = (chat.Session.Id, chat.WorkingDirectory);
        var review = await _merge.ReviewAsync(chat.Root, session, _lifetime.Token);
        var dialog = new WorktreeReviewDialog(_merge, review, chat.IsWritable);
        if (!await dialog.ShowDialog<bool>(this))
        {
            return;
        }

        await chat.EnsureWritableAsync(_lifetime.Token);
        var request = (session, review, (Func<bool>)(() => !FilePane.IsDirty && chat.IsWritable));
        await _merge.ApplyAsync(chat.Root, request, _lifetime.Token);
    }

    private async Task SendAsync()
    {
        if (Chat is not { CanSend: true, IsRunning: false } chat ||
            PromptInput.Text is not { } text || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (chat.NeedsMcpConsent)
        {
            var names = string.Join(", ", chat.Configuration.Servers);
            var message = UiText.Format("AllowMcpMessage", names);
            var title = UiText.Get("McpServers");
            var choice = await ChoiceDialog.ShowAsync(this, (title, message), UiText.Get("Approve"), UiText.Get("SkipMcp"));
            if (choice < 0)
            {
                return;
            }

            chat.SetMcpConsent(choice == 0);
        }

        WorktreeAutoMerge? autoMerge = null;
        if (AutoMergeEnabled(chat))
        {
            Func<WorktreeReview, CancellationToken, Task> apply = (review, token) =>
                Dispatcher.UIThread.InvokeAsync(() => ApplyAutoMergeAsync(chat, review, token));
            autoMerge = new WorktreeAutoMerge(_merge, apply);
        }
        if (Project?.Sessions.FirstOrDefault(session => session.Id == chat.Session.Id) is { Title: null })
        {
            var title = SavedSession.TitleFromPrompt(text);
            await UpdateProjectAsync(chat.Root, project =>
            {
                var sessions = project.Sessions.Select(session => session.Id == chat.Session.Id && session.Title is null
                    ? session with { Title = title } : session);
                return project with { Sessions = sessions.ToArray() };
            });
        }

        if (chat.Start(text, _lifetime.Token, autoMerge))
        {
            PromptInput.Text = null;
        }
    }

    private bool AutoMergeEnabled(ProjectChat chat) =>
        chat.WorktreeAvailable && chat.IsWritable && _workspace.Preferences.AllowsAutoMerge(chat.Session.AutoMerge);

    private async Task ApplyAutoMergeAsync(ProjectChat chat, WorktreeReview review, CancellationToken token)
    {
        if (_working || _closing || !FilePane.CanMerge || !AutoMergeEnabled(chat))
        {
            return;
        }

        _working = true;
        try
        {
            RenderChat();
            await chat.EnsureWritableAsync(token);
            var session = (chat.Session.Id, chat.WorkingDirectory);
            var request = (session, review, (Func<bool>)(() => !_closing && FilePane.CanMerge && AutoMergeEnabled(chat)));
            await _merge.ApplyAsync(chat.Root, request, token);
        }
        finally
        {
            _working = false;
            if (!_closing)
            {
                RenderChat();
            }
        }
    }

    private async Task ShowConfigurationAsync()
    {
        if (Project is not { } project)
        {
            return;
        }

        var chat = Chat;
        var configuration = await _configurations.LoadAsync(project.Root, _lifetime.Token);
        var folder = Path.Combine(project.Root, ".parley");
        var dialog = new ConfigurationDialog(configuration, folder, _configurations.GlobalFolder);
        dialog.UpdateServers(chat?.McpStatuses);
        void Update(ProjectChat active) => dialog.UpdateServers(active.McpStatuses);
        if (chat is not null)
        {
            chat.Changed += Update;
        }

        try
        {
            await dialog.ShowDialog(this);
        }
        finally
        {
            if (chat is not null)
            {
                chat.Changed -= Update;
            }
        }
    }

    private async void RunAsync(Func<Task> operation)
    {
        if (_working || _closing)
        {
            return;
        }

        _working = true;
        WorkspaceError.IsVisible = false;
        RenderChat();
        try
        {
            await operation();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (AgentBackendException error) when (error.Code.StartsWith("worktree_", StringComparison.Ordinal))
        {
            WorkspaceError.Text = UiText.Get(error.Code);
            WorkspaceError.IsVisible = true;
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
        finally
        {
            _working = false;
            if (!_closing)
            {
                RenderWorkspace();
            }
        }
    }

    private void RenderWorkspace()
    {
        var selected = Project;
        var selectionChanged = !WorkspacePaths.Equal(_shownProject, selected?.Root) || _shownSession != selected?.SelectedSession;
        _shownProject = selected?.Root;
        _shownSession = selected?.SelectedSession;
        for (var index = 0; index < _workspace.Projects.Count; index++)
        {
            var project = _workspace.Projects[index];
            var root = project.Root;
            if (!_rows.TryGetValue(root, out var row))
            {
                row = CreateProjectRow(root);
                _rows.Add(root, row);
                ProjectRows.Children.Insert(index, row);
            }
            else
            {
                var position = ProjectRows.Children.IndexOf(row);
                if (position != index)
                {
                    ProjectRows.Children.Move(position, index);
                }
            }

            if (selectionChanged && WorkspacePaths.Equal(root, selected?.Root))
            {
                row.Expand();
            }

            RenderRow(project, row);
        }

        for (var index = ProjectRows.Children.Count - 1; index >= _workspace.Projects.Count; index--)
        {
            var row = (ProjectNavigationRow)ProjectRows.Children[index];
            _rows.Remove(row.Root);
            ProjectRows.Children.RemoveAt(index);
        }

        ProjectRows.IsEnabled = !_working;
        RenderChat();
    }

    private ProjectNavigationRow CreateProjectRow(string root)
    {
        var row = new ProjectNavigationRow(root);
        row.ProjectRequested += () => RunAsync(() => SelectProjectAsync(root));
        row.RemoveRequested += () => RunAsync(() => RemoveProjectAsync(root));
        row.SessionRequested += id => RunAsync(() => SelectSessionAsync(root, id));
        row.ExpansionChanged += () =>
        {
            if (_workspace.Find(root) is { } project)
            {
                RenderRow(project, row);
            }
        };
        return row;
    }

    private void RenderRow(WorkspaceProject project, ProjectNavigationRow row)
    {
        var chat = _chats.Find(project.Root);
        var selected = WorkspacePaths.Equal(project.Root, _workspace.SelectedProject);
        row.Update(project, chat, selected);
    }

    private void OnChatChanged(ProjectChat chat) => OnChatChanged(chat, trim: true);

    private void OnChatChanged(ProjectChat chat, bool trim)
    {
        if (_closing)
        {
            return;
        }

        if (_workspace.Find(chat.Root) is { } project && _rows.TryGetValue(chat.Root, out var row))
        {
            RenderRow(project, row);
        }

        UpdateRestartAvailability();
        if (ReferenceEquals(chat, Chat))
        {
            RenderChat();
        }
        else if (trim && !chat.IsRunning)
        {
            _selectionLoad = TrimAfterAsync(_selectionLoad);
        }
    }

    private void RenderChat()
    {
        var project = Project;
        var chat = Chat;
        _rendering = true;
        try
        {
            ProjectTitle.Text = project?.Name;
            ProjectLocation.Text = project?.Root;
            ToolTip.SetTip(ProjectLocation, project?.Root);
            ProjectHeader.IsVisible = project is not null;
            EmptyWorkspacePane.IsVisible = project is null;
            EmptyChatPane.IsVisible = chat is null;
            ProjectPane.IsVisible = project is not null;
            ChatPane.IsVisible = chat is not null;
            var fileRoot = chat is { HasWorktree: true, WorktreeAvailable: false } ? null
                : chat?.WorkingDirectory ?? project?.Root;
            var visibleRoot = IsOpeningChat ? null : fileRoot;
            FilePane.SetRoot(visibleRoot, project?.Name);
            FilePane.IsEnabled = !_working && !IsOpeningChat;
            AddProjectButton.IsEnabled = !_working;
            EmptyWorkspaceAction.IsEnabled = !_working;
            PaletteButton.IsEnabled = !_working;
            PreferencesButton.IsEnabled = !_working;
            UpdateRestartAvailability();
            ProjectRows.IsEnabled = !_working;
            ProjectActionsButton.IsEnabled = !_working;
            ConfigurationButton.IsEnabled = !_working;
            SettingsButton.IsEnabled = !_working && !IsOpeningChat && chat is not { IsRunning: true };
            UpdateNewChatActions();
            EmptyChat.Text = UiText.Get(IsOpeningChat ? "LoadingChat" : "EmptyProject");
            if (!ReferenceEquals(chat, _shownChat))
            {
                if (_shownChat is not null)
                {
                    _shownChat.Draft = PromptInput.Text;
                }

                PromptInput.Text = chat?.Draft;
                _shownChat = chat;
            }

            if (project is null || chat is null)
            {
                Interaction.Children.Clear();
                InteractionCard.IsVisible = false;
                _shownApproval = null;
                RenderTranscript(null);
                return;
            }

            UpdateChatControls(chat);
            RenderTranscript(chat.Transcript);
            RenderInteraction(chat);
        }
        finally
        {
            _rendering = false;
        }
    }

    private void UpdateNewChatActions()
    {
        var chat = Chat;
        var canCreate = !_working && !IsOpeningChat && chat is not ({ IsRunning: true } or { IsWritable: false });
        EmptyChatAction.IsVisible = !IsOpeningChat;
        EmptyChatAction.IsEnabled = canCreate;
        NewChatButton.IsVisible = Project is not null &&
            (chat is not null || IsOpeningChat || ReferenceEquals(ProjectPane.SelectedItem, FilesTab));
        NewChatButton.IsEnabled = canCreate;
    }

    private void UpdateChatControls(ProjectChat chat)
    {
        var editable = !_working && chat.CanSend && !chat.IsRunning;
        var modes = chat.WorktreeAvailable ? WorktreeModes : Modes;
        if (!ReferenceEquals(modes, _shownModes))
        {
            ModePicker.ItemsSource = modes.Select(mode => UiText.Get("Mode" + mode)).ToArray();
            _shownModes = modes;
        }

        ModePicker.SelectedIndex = Array.IndexOf(modes, chat.Session.Mode);
        ModePicker.IsEnabled = editable;
        PromptInput.IsEnabled = editable;
        SendButton.IsVisible = !chat.IsRunning;
        SendButton.IsEnabled = editable;
        CancelTurnButton.IsVisible = chat.IsRunning;
        ForceStopButton.IsVisible = chat.IsRunning;
        WorktreeStatus.Text = chat.WorktreeAvailable
            ? UiText.Format("WorktreeActive", chat.WorkingDirectory)
            : UiText.Get(chat.HasWorktree ? "WorktreeUnavailable" : "MainWorkingTree");
        ToolTip.SetTip(WorktreeStatus, chat.WorkingDirectory);
        OpenWorktreeButton.IsVisible = chat.WorktreeAvailable;
        OpenWorktreeButton.IsEnabled = !_working;
        ReviewWorktreeButton.IsVisible = chat.WorktreeAvailable;
        ReviewWorktreeButton.IsEnabled = !_working && !chat.IsRunning;
        RemoveWorktreeButton.IsVisible = chat.WorktreeAvailable;
        RemoveWorktreeButton.IsEnabled = editable;
        AutoMergeOptions.IsVisible = chat.WorktreeAvailable;
        WorktreeActions.IsVisible = chat.WorktreeAvailable;
        var defaultLabel = UiText.Get(_workspace.Preferences.AutoMerge ? "AutoMergeDefaultOn" : "AutoMergeDefaultOff");
        string[] choices = [defaultLabel, UiText.Get("AutoMergeOn"), UiText.Get("AutoMergeOff")];
        if (AutoMergePicker.ItemsSource is not string[] previousChoices || previousChoices[0] != defaultLabel)
        {
            AutoMergePicker.ItemsSource = choices;
        }

        AutoMergePicker.SelectedIndex = (int)chat.Session.AutoMerge;
        AutoMergePicker.IsEnabled = editable;
    }

    private void RenderInteraction(ProjectChat chat)
    {
        if (chat.Approval is { } approval)
        {
            InteractionCard.IsVisible = true;
            if (!ReferenceEquals(approval, _shownApproval))
            {
                Interaction.Children.Clear();
                var panel = new ApprovalPanel(approval);
                Interaction.Children.Add(panel);
                _shownApproval = approval;
            }

            return;
        }

        Interaction.Children.Clear();
        _shownApproval = null;
        InteractionCard.IsVisible = !chat.CanSend;
        if (chat.CanSend)
        {
            return;
        }

        var label = chat.HasWorktree && !chat.WorktreeAvailable ? "WorktreeUnavailable"
            : chat.BlockingLease is null ? "LeaseLost" : "ReadOnly";
        var message = new TextBlock { Text = UiText.Get(label), TextWrapping = TextWrapping.Wrap };
        message.Classes.Add("warning");
        Interaction.Children.Add(message);
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var reconnect = new Button { Content = UiText.Get("Reconnect"), IsEnabled = !_working };
        reconnect.Click += (_, _) => RunAsync(() => chat.ReconnectAsync(_lifetime.Token));
        actions.Children.Add(reconnect);
        if (chat.CanTakeOver)
        {
            var takeover = new Button { Content = UiText.Get("Takeover"), IsEnabled = !_working };
            takeover.Click += (_, _) => RunAsync(() => chat.TakeoverAsync(_lifetime.Token));
            actions.Children.Add(takeover);
        }

        Interaction.Children.Add(actions);
    }

    private void RenderTranscript(ChatTranscript? transcript)
    {
        var switched = !ReferenceEquals(transcript, _shownTranscript);
        if (switched || (transcript?.Lines.Count ?? 0) < _shownLines)
        {
            Messages.Children.Clear();
            _shownLines = 0;
            _lastMessage = null;
            _shownTranscript = transcript;
        }

        if (transcript is null)
        {
            return;
        }

        var follow = switched || TranscriptScroll.Offset.Y + TranscriptScroll.Viewport.Height >= TranscriptScroll.Extent.Height - 32;
        var lines = transcript.Lines;
        if (_shownLines > 0 && _lastMessage is not null)
        {
            _lastMessage.Text = lines[_shownLines - 1].Content.ToString();
        }

        var limit = Math.Min(lines.Count, _shownLines + 128);
        for (var index = _shownLines; index < limit; index++)
        {
            var line = lines[index];
            var heading = new TextBlock { Text = line.Title };
            heading.Classes.Add("caption");
            var body = new SelectableTextBlock
            {
                Text = line.Content.ToString(),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                LineHeight = 21,
            };
            var message = new StackPanel { Spacing = 4, Children = { heading, body } };
            var card = new Border { Child = message };
            switch (line.Label)
            {
                case "SpeakerUser":
                    card.Classes.Add("inset");
                    card.HorizontalAlignment = HorizontalAlignment.Right;
                    card.MaxWidth = 608;
                    break;
                case "SpeakerNotice":
                    card.Classes.Add("inset");
                    heading.Classes.Add("info");
                    break;
                case "SpeakerError":
                    card.Classes.Add("inset");
                    heading.Classes.Add("danger");
                    break;
            }

            Messages.Children.Add(card);
            _lastMessage = body;
        }

        _shownLines = limit;
        if (follow)
        {
            Dispatcher.UIThread.Post(() => TranscriptScroll.ScrollToEnd(), DispatcherPriority.Background);
        }

        if (_shownLines < lines.Count && !_transcriptRenderQueued)
        {
            _transcriptRenderQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _transcriptRenderQueued = false;
                if (!_closing)
                {
                    RenderTranscript(Chat?.Transcript);
                }
            }, DispatcherPriority.Background);
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_closed)
        {
            return;
        }

        args.Cancel = true;
        if (_closing || _working)
        {
            return;
        }

        _working = true;
        try
        {
            if (!await FilePane.CloseForWorkspaceChangeAsync(this))
            {
                _restartAfterUpdate = false;
                return;
            }
        }
        finally
        {
            _working = false;
        }

        _closing = true;
        _lifetime.Cancel();
        try
        {
            await _updateCheck;
            await _selectionLoad;
            var disposals = _chats.Values.Select(chat => chat.DisposeAsync().AsTask()).ToArray();
            await Task.WhenAll(disposals);
            if (_updates is not null && _preparedUpdate is { } update)
            {
                await _updates.ApplyAsync(update, _restartAfterUpdate);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Parley Desktop shutdown failed: {error.Message}");
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
        finally
        {
            FilePane.Dispose();
            _http.Dispose();
            _lifetime.Dispose();
            _closed = true;
            Close();
        }
    }
}
