using System.Diagnostics;
using System.Runtime.CompilerServices;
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
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Chat.UnityDiagnostics;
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
    private static readonly PermissionMode[] Modes = [PermissionMode.Manual, PermissionMode.AcceptEdits, PermissionMode.Plan, PermissionMode.DontAsk];
    private static readonly PermissionMode[] LegacySharedCodexModes = [PermissionMode.Manual, PermissionMode.Plan, PermissionMode.DontAsk];
    private static readonly PermissionMode[] WorktreeModes = [.. Modes, PermissionMode.BypassPermissions];
    private static readonly PermissionMode[] ClaudeModes = [.. Modes, PermissionMode.Auto];
    private static readonly PermissionMode[] ClaudeWorktreeModes = [.. ClaudeModes, PermissionMode.BypassPermissions];
    private static readonly TimeSpan BusyRevealDelay = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly ProjectChatCache _chats = new();
    private readonly ConditionalWeakTable<PendingApproval, Tuple<Control, string>> _requestCards = new();
    private readonly Dictionary<Guid, string> _drafts = [];
    private readonly Dictionary<string, ProjectNavigationRow> _rows = new(WorkspacePaths.Comparer);
    private readonly OperatingSystemSessionFileLocks _locks = new();
    private readonly DesktopProcessRunner _processes = new();
    private readonly WorkspaceStore _store;
    private readonly HttpClient _http;
    private readonly BackendFactory _backend;
    private readonly BackendSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly ProjectConfigurations _configurations;
    private readonly GitWorktrees _worktrees;
    private readonly WorktreeMerge _merge;
    private InstalledUpdates? _updates;
    private readonly string? _previewDirectory;
    private volatile WorkspaceState _workspace = new();
    private ChatTranscript? _shownTranscript;
    private ProjectChat? _shownChat;
    private string? _shownProject;
    private Guid? _shownSession;
    private PermissionMode[]? _shownModes;
    private Task _selectionLoad = Task.CompletedTask;
    private Task _updateCheck = Task.CompletedTask;
    private CancellationTokenSource? _selectionCancellation;
    private VelopackAsset? _preparedUpdate;
    private int _shownLines;
    private bool _restoreTranscriptPosition;
    private bool _transcriptRenderQueued;
    private bool _groupedTranscript;
    private bool _restartAfterUpdate;
    private bool _updateCheckFailed;
    private bool _working;
    private bool _busyVisible;
    private int _busyGeneration;
    private bool _rendering;
    private bool _closing;
    private bool _closed;
    private bool _attentionOnly;

    private WorkspaceProject? Project => _workspace.SelectedProject is { } root ? _workspace.Find(root) : null;
    private ProjectChat? Chat => Project is { SelectedSession: { } id } project &&
        _chats.Find(id) is { } chat && WorkspacePaths.Equal(project.Root, chat.Root) ? chat : null;
    private bool IsOpeningChat => _selectionCancellation is not null && Project?.SelectedSession is not null && Chat is null;

    public MainWindow() : this(WorkspacePaths.SettingsDirectory())
    {
    }

    internal MainWindow(string directory, bool preview = false)
    {
        InitializeComponent();
        _previewDirectory = preview ? directory : null;
        var testProfile = WorkspacePaths.TestProfile;
        _updates = preview || testProfile is not null ? null : InstalledUpdates.Create();
        Action? profileGuard = preview || testProfile is null ? null : testProfile.RequireSame;
        _store = new WorkspaceStore(directory, _locks, profileGuard);
        _projectsDirectory = Path.Combine(directory, "projects");
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var processes = _processes;
        _worktrees = new GitWorktrees(processes, _locks);
        var git = _worktrees.Commands;
        _merge = new WorktreeMerge(git, _worktrees, _locks);
        ISecretStore secrets = preview ? new PreviewSecretStore() : OsSecretStore.Create(processes);
        if (!preview && testProfile is not null)
            secrets = new ProfileSecretStore(secrets, testProfile.CredentialPrefix, profileGuard);
        _secrets = secrets;
        _personalDot = CreatePersonalDot(directory, preview, profileGuard);
        _backend = new BackendFactory(processes, _http, secrets, preview);
        _settings = new BackendSettings(secrets);
        var home = _previewDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var global = preview ? Path.Combine(home, ".parley") : testProfile?.GlobalDirectory ?? Path.Combine(home, ".parley");
        var transports = new McpTransportFactory(processes, _http);
        _configurations = new ProjectConfigurations(global, secrets, transports);
        Localize();
        ProjectRows.IsEnabled = false;
        Opened += OnOpened;
        Closing += OnClosing;
        AddProjectButton.Click += (_, _) => ShowProjectMenu();
        ProjectLocation.PointerPressed += (_, e) =>
        {
            if (Project is { IsMultiFolder: true } project && e.GetCurrentPoint(ProjectLocation).Properties.IsLeftButtonPressed)
                RunAsync(() => ManageFoldersAsync(project));
        };
        EmptyWorkspaceAction.Click += (_, _) => RunAsync(AddProjectAsync);
        PaletteButton.Click += (_, _) => RunAsync(() => ShowPaletteAsync(projectsOnly: false));
        ConfigurationButton.Click += (_, _) => OpenSettings(SettingsCategory.McpAndSkills);
        SettingsButton.Click += (_, _) => OpenSettings(SettingsCategory.Providers);
        PreferencesButton.Click += (_, _) => OpenSettings(SettingsCategory.Appearance);
        UpdateButton.Click += (_, _) => ShowWhatsNew();
        UpdateRailButton.Click += (_, _) => ShowWhatsNew();
        NewChatButton.Click += (_, _) => RunAsync(NewSessionAsync);
        EmptyNewChatButton.Click += (_, _) => RunAsync(NewSessionAsync);
        EmptyHistoryButton.Click += (_, _) => RunAsync(ShowHistoryAsync);
        RenderRoleMenu();
        JumpToLatestButton.Click += (_, _) =>
        {
            PromptInput.Focus();
            TranscriptScroll.ScrollToEnd();
        };
        TranscriptScroll.ScrollChanged += (_, _) => UpdateTranscriptPosition();
        HistoryButton.Click += (_, _) => RunAsync(ShowHistoryAsync);
        BindSettings();
        BindComposer();
        BindLeadAgent();
        BindChatDetails();
        DelegationBarButton.Click += (_, _) => ShowDetails(ChatDetailsSection.Agents);
        BindShell();
        BindPersonalDot();
        BindSplit();
        FilePane.FileSaved += () => RefreshWorktreeChanges(Chat, invalidate: true);
        BindPreview();
        ProjectPane.SelectionChanged += (_, args) =>
        {
            if (ReferenceEquals(args.Source, ProjectPane))
            {
                UpdateNewChatActions();
                UpdateDetailsVisibility();
                RenderLeadAgent(Chat);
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
        ProjectsHeading.Text = UiText.Get("Projects").ToUpperInvariant();
        var addProject = UiText.Get("AddProject");
        EmptyWorkspaceAction.Content = addProject;
        LineIcon.Label(AddProjectButton, addProject);
        PaletteLabel.Text = UiText.Get("SearchWorkspace");
        PaletteShortcutLabel.Text = UiText.Get(OperatingSystem.IsMacOS() ? "PaletteShortcutMac" : "PaletteShortcut");
        AutomationProperties.SetName(PaletteButton, UiText.Get("CommandPalette"));
        ToolTip.SetTip(PaletteButton, PaletteShortcutLabel.Text);
        var projectActions = UiText.Get("ProjectActions");
        LineIcon.Label(ProjectActionsButton, projectActions);
        SettingsButton.Header = UiText.Get("BackendSettings");
        PreferencesLabel.Text = UiText.Get("Preferences");
        ConfigurationButton.Header = UiText.Get("ProjectConfiguration");
        var newChat = UiText.Get("NewChat");
        LineIcon.Label(NewChatButton, newChat);
        LineIcon.Label(NewRoleButton, UiText.Get("NewRoleChat"));
        LineIcon.Label(HistoryButton, UiText.Get("ChatHistory"));
        EmptyNewChatButton.Content = UiText.Get("NewChat");
        EmptyHistoryButton.Content = UiText.Get("ChatHistory");
        ChatTabLabel.Text = UiText.Get("ChatTab");
        FilesTabLabel.Text = UiText.Get("FilesTab");
        AutomationProperties.SetName(ChatTab, ChatTabLabel.Text);
        AutomationProperties.SetName(FilesTab, FilesTabLabel.Text);
        EmptyState.Text = UiText.Get("EmptyWorkspace");
        EmptyChat.Text = UiText.Get("EmptyProject");
        LineIcon.Label(OpenWorktreeButton, UiText.Get("OpenFolder"));
        LineIcon.Label(ReviewWorktreeButton, UiText.Get("ReviewWorktree"));
        AutoMergeLabel.Text = UiText.Get("AutoMergeLabel");
        LineIcon.Label(RemoveWorktreeButton, UiText.Get("RemoveWorktree"));
        LineIcon.Label(SendButton, UiText.Get("Send"));
        LineIcon.Label(JumpToLatestButton, UiText.Get("JumpToLatest"));
        LineIcon.Label(CancelTurnButton, UiText.Get("StopTask"));
        LineIcon.Label(ForceStopButton, UiText.Get("ForceStop"));
        PromptInput.Watermark = UiText.Get("Prompt");
        ToolTip.SetTip(ModePicker, UiText.Get("ModeHelp"));
        AutomationProperties.SetName(ModePicker, UiText.Get("Permissions"));
        AutomationProperties.SetName(AutoMergePicker, AutoMergeLabel.Text);
        AutomationProperties.SetName(PromptInput, UiText.Get("Prompt"));
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        Shell.MacWorkspaceWindow.Configure(this);
        if (_previewDirectory is null)
            _personalDot.Start();
        RunAsync(LoadAsync);
    }

    private async Task LoadAsync()
    {
        if (_previewDirectory is { } preview)
        {
            if (StartScreen == "empty")
            {
                ApplyWorkspaceTheme(StartTheme);
                RenderWorkspace();
                await OpenPreviewStartAsync();
                return;
            }
            var folder = Directory.CreateDirectory(Path.Combine(preview, "parley-desktop"));
            var readme = Path.Combine(folder.FullName, "README.md");
            await File.WriteAllTextAsync(readme, "# Example project\n\nReview the project before making changes.\n", _lifetime.Token);
            await SeedPreviewRepositoryAsync(folder.FullName);
            var settings = Directory.CreateDirectory(Path.Combine(preview, ".parley"));
            const string servers = "{\n  \"mcpServers\": {\n    \"everything\": { \"transport\": \"stdio\", \"command\": \"npx\", \"args\": [\"-y\", \"@modelcontextprotocol/server-everything\"] },\n    \"docs\": { \"transport\": \"http\", \"url\": \"https://example.com/mcp\" }\n  }\n}";
            await File.WriteAllTextAsync(Path.Combine(settings.FullName, "mcp.json"), servers, _lifetime.Token);
            var root = WorkspacePaths.Normalize(folder.FullName);
            var profile = new BackendProfile(BackendKind.Codex) { Model = "gpt-5.5" };
            var project = new WorkspaceProject(root, profile);
            _workspace = await _store.UpdateAsync(state => state.Put(project) with
            {
                SelectedProject = root, Preferences = state.Preferences with { Theme = StartTheme }
            }, _lifetime.Token);
            ApplyWorkspaceTheme(StartTheme);
            await ReloadRolesAsync();
            RenderWorkspace();
            await OpenPreviewStartAsync();
            return;
        }

        _workspace = await _store.ReadAsync(_lifetime.Token);
        if (WorkspacePaths.TestProfile is null)
            _updates = InstalledUpdates.Create(_workspace.Preferences.UpdateChannel);
        ApplyWorkspaceTheme(_workspace.Preferences.Theme);
        RestoreSelectedChat();
        if (_workspace.Preferences.DownloadUpdatesAutomatically)
        {
            _updateCheck = PrepareUpdateAsync();
        }
        await ReloadRolesAsync();
    }

    private async Task PrepareUpdateAsync()
    {
        if (_updates is null)
        {
            return;
        }

        var token = _lifetime.Token;
        _updateCheckFailed = false;
        try
        {
            _preparedUpdate = await Task.Run(() => _updates.DownloadAsync(token), token);
            if (!_closing && _preparedUpdate is { } update)
            {
                ShowUpdateAvailable(update.Version.ToString());
                UpdateRestartAvailability();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            _updateCheckFailed = true;
            Trace.TraceWarning($"Parley Desktop update check failed: {error.Message}");
        }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_closing && SettingsView.IsVisible && _settingsCategory == SettingsCategory.Updates)
                {
                    ShowUpdates();
                }
            });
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

    private void UpdateRestartAvailability()
    {
        var available = UpdateButton.IsVisible && !_working && !_chats.Values.Any(chat => chat.IsRunning);
        UpdateButton.IsEnabled = available;
        UpdateRailButton.IsEnabled = available;
        if (_settingsRestartUpdate is { } restart)
        {
            restart.IsEnabled = available;
        }
    }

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

        if (!await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var profile = new BackendProfile(BackendKind.None);
        var project = new WorkspaceProject(root, profile) { DraftMode = _workspace.Preferences.DefaultPermission };
        _workspace = await _store.UpdateAsync(state =>
        {
            var added = state.Find(root) is null ? state.Put(project) : state;
            return added with { SelectedProject = root };
        }, _lifetime.Token);
        RestoreSelectedChat();
        ProjectPane.SelectedItem = ChatTab;
        PromptInput.Focus();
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

    private async Task RemoveProjectAsync(string root)
    {
        ReleaseFinishedLeadOwners();
        if (_leadRuns.Any(run => WorkspacePaths.Equal(run.Value.Root, root)) ||
            _chats.Values.Any(chat => WorkspacePaths.Equal(chat.Root, root) && (chat.IsRunning || chat.PreventRetirement)) ||
            WorkspacePaths.Equal(_workspace.SelectedProject, root) && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var removedProject = _workspace.Find(root);
        if (removedProject is null)
        {
            return;
        }

        var title = UiText.Get("RemoveProject");
        var message = UiText.Format("RemoveWorkspaceProject", removedProject.Name);
        var cancel = UiText.Get("CancelAction");
        if (await ChoiceDialog.ShowDangerAsync(this, (title, message), title, cancel) != 0 ||
            _chats.Values.Any(chat => WorkspacePaths.Equal(chat.Root, root) && (chat.IsRunning || chat.PreventRetirement)))
        {
            return;
        }

        var previous = _workspace.SelectedProject;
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

        var openChats = _chats.Values.Where(chat => WorkspacePaths.Equal(chat.Root, root)).ToArray();
        for (var index = 0; index < openChats.Length; index++)
        {
            var removed = openChats[index];
            _chats.Remove(removed.Session.Id);
            removed.Changed -= OnChatChanged;
            await removed.DisposeAsync();
        }

        for (var index = 0; index < removedProject.Sessions.Count; index++)
        {
            _drafts.Remove(removedProject.Sessions[index].Id);
        }

        if (selectionChanged)
        {
            RestoreSelectedChat();
        }
    }

    private Task NewSessionAsync() => NewSessionAsync(null);

    private async Task NewSessionAsync(RolePreset? role)
    {
        if (Project is not { } project || IsOpeningChat ||
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var current = _workspace.LastChoice(ComposerProfile);
        var profile = role is null ? current : ResolveRoleProfile(role, current, project);
        if (profile is null)
        {
            return;
        }

        var mode = _workspace.Preferences.DefaultPermission;
        var configuration = await _configurations.LoadAsync(project.Root, _lifetime.Token);
        var options = DefaultOptions(configuration);
        var saved = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow)
        {
            DraftWorktree = false, Mode = mode, Options = options, Role = role?.Name, RolePreset = role,
            Title = role is null ? null : RoleLabel(role)
        };
        await UpdateProjectAsync(project.Root, current => current with
        {
            Sessions = [.. current.Sessions, saved], SelectedSession = saved.Id
        });
        PreservePaneSelection(project.SelectedSession, saved.Id);
        RestoreSelectedChat(configuration);
        await _selectionLoad;
        ProjectPane.SelectedItem = ChatTab;
        Dispatcher.UIThread.Post(() => PromptInput.Focus());
        _ = EnsureComposerDataAsync();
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
        catch (AgentBackendException error) when (error.Code == "desktop_retired_runtime_cleanup_failed")
        {
            WorkspaceError.Text = UiText.Get("RetiredRuntimeCleanupFailed");
            WorkspaceError.IsVisible = true;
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
                    _ = EnsureComposerDataAsync();
                }
            }

            cancellation.Dispose();
        }
    }

    private async Task OpenSelectedChatAsync(
        (string Root, SavedSession Saved, ProjectConfiguration? Configuration) selection, CancellationToken token)
    {
        var (root, saved, _) = selection;
        if (_chats.Find(saved.Id) is not null)
        {
            _chats.Touch(saved.Id);
            return;
        }

        var chat = await Task.Run(() => ReadChatAsync(selection, token), token);
        if (token.IsCancellationRequested)
        {
            await chat.DisposeAsync();
            token.ThrowIfCancellationRequested();
        }

        if (_chats.Find(saved.Id) is not null)
        {
            await chat.DisposeAsync();
            _chats.Touch(saved.Id);
            return;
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
        var access = saved.DraftWorktree.HasValue ? null : await persistence.AcquireAsync(saved, token);
        var context = (root, saved, persistence);
        var projectFolders = _workspace.Find(root) is { IsMultiFolder: true } shared
            ? new ProjectFolderAccess(shared, _store) : null;
        Func<BackendProfile, IAgentBackend> create = profile => _backend.Create(profile, null, projectFolders);
        var runtime = (create, _configurations, configuration);
        var diagnosticClient = _previewDirectory is null
            ? new UnityDiagnosticClient(new UnityCliProcess(_processes, _processes), UnityDiagnosticPaths.InstalledCliPath()) : null;
        var chat = new ProjectChat(context, access, runtime) { UnityDiagnosticsClient = diagnosticClient, ProjectFolders = projectFolders };
        try
        {
            if (chat.IsDraft)
            {
                chat.DraftBase = await ReadDraftBaseAsync(root, token);
            }
            else
            {
                await chat.RefreshWorktreeAsync(token);
                await chat.RefreshHistoryAsync(token);
            }
            chat.Persist = (saved, cancellation) => PersistChatAsync(root, saved, cancellation);
            chat.PersistAutoSkillConsumption = (delivered, cancellation) => PersistAutoSkillConsumptionAsync(chat, delivered, cancellation);
            chat.PersistApprovedMode = mode => SaveApprovedModeAsync(chat, mode);
            chat.RestoreDraft = submission => RestoreComposerDraft(chat, submission);
            ConfigureLaunch(chat, root);
            chat.RunDelegations = RunDelegationsAsync;
            chat.ReadAllowRules = () => _workspace.Find(root)?.AllowRules ?? [];
            chat.VerifyAutoApproval = (expected, admit, cancellation) => _store.AuthorizeApprovalAsync(state =>
            {
                var project = state.Find(root);
                var actual = project?.Sessions.FirstOrDefault(session => session.Id == expected.Id);
                if (project is null || actual is not { IsOpen: true } ||
                    actual.ActiveRuntime != expected.ActiveRuntime || actual.Profile != expected.Profile ||
                    actual.Mode != expected.Mode)
                    return false;
                var durableOptIn = actual.HasCurrentBroadAutoApproval(expected);
                return admit(project.AllowRules, durableOptIn, actual.HasCurrentMcpApprovalScope(expected));
            }, chat.EnsureWritableAsync, cancellation);
            chat.ReadMaxDelegationHops = () => Math.Clamp(_workspace.Preferences.MaxDelegationHops, 1, 12);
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
        ReleaseFinishedLeadOwners();
        var selected = Project?.SelectedSession;
        var other = _leftPane == selected ? _rightPane : _leftPane;
        var evicted = _chats.TakeEvictions((selected, other));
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

    private async Task UpdateProjectAsync(string root, Func<WorkspaceProject, WorkspaceProject> update, CancellationToken? token = null)
    {
        var updated = await _store.UpdateAsync(state =>
        {
            var current = state.Find(root);
            return current is null ? state : state.Put(update(current));
        }, token ?? _lifetime.Token);
        _workspace = updated with { SelectedProject = _workspace.SelectedProject };
    }

    private async Task SelectSessionAsync(string root, Guid id)
    {
        if (_workspace.Find(root)?.Sessions.Any(session => session.Id == id) != true)
        {
            return;
        }

        if ((!WorkspacePaths.Equal(_workspace.SelectedProject, root) || Project?.SelectedSession != id) &&
            !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var previous = Project?.SelectedSession;
        _workspace = await _store.UpdateAsync(state =>
        {
            var project = state.Find(root);
            if (project?.Sessions.Any(session => session.Id == id) != true)
            {
                return state;
            }

            var sessions = project.Sessions.Select(session => session.Id == id && !session.IsOpen
                ? session with { IsOpen = true } : session).ToArray();
            return state.Put(project with { SelectedSession = id, Sessions = sessions }) with { SelectedProject = root };
        }, _lifetime.Token);
        PreservePaneSelection(previous, id);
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
        if (Dialogs.IsOpen)
        {
            return;
        }
        if (_personalDotMode && !SettingsView.IsVisible)
        {
            HandlePersonalDotShortcut(args, primary);
            return;
        }
        if (args.Key == Key.Enter && args.KeyModifiers == primary && WorkspaceView.IsVisible &&
            ActiveChatPane.InteractionCard.IsVisible && ActiveChatPane.Interaction.Children.FirstOrDefault() is QuestionCard question)
        {
            args.Handled = true;
            question.Advance();
            return;
        }

        if (HandleComposerSuggestion(args))
        {
            args.Handled = true;
        }
        else if (args.Key == Key.K && (args.KeyModifiers == primary || args.KeyModifiers == (primary | KeyModifiers.Shift)))
        {
            var projectsOnly = args.KeyModifiers.HasFlag(KeyModifiers.Shift);
            RunAsync(() => ShowPaletteAsync(projectsOnly));
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && SettingsView.IsVisible && !_working)
        {
            CloseSettings();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && AgentGraphHost.IsVisible)
        {
            ShowWorkspaceScreen();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && SidePanel.IsVisible && WorkspaceView.IsVisible)
        {
            SetChatDetailsOpen(false);
            args.Handled = true;
        }
        else if ((args.Key == Key.N || args.Key == Key.T) && args.KeyModifiers == primary && WorkspaceView.IsVisible)
        {
            RunAsync(NewSessionAsync);
            args.Handled = true;
        }
        else if (args.Key == Key.W && args.KeyModifiers == primary && WorkspaceView.IsVisible &&
            Project is { SelectedSession: { } close } project)
        {
            RunAsync(() => CloseSessionAsync(project, close));
            args.Handled = true;
        }
        else if (args.Key == Key.Tab && args.KeyModifiers.HasFlag(primary) && WorkspaceView.IsVisible)
        {
            var direction = args.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1;
            RunAsync(() => SelectAdjacentTabAsync(direction));
            args.Handled = true;
        }
        else if (args.Key == Key.B && args.KeyModifiers == primary && WorkspaceView.IsVisible)
        {
            SetSidebarCollapsed(!_sidebarCollapsed);
            args.Handled = true;
        }
        else if (args.Key == Key.I && args.KeyModifiers == primary && WorkspaceView.IsVisible)
        {
            ShowWorkspaceScreen();
            SetChatDetailsOpen(!SidePanel.IsVisible);
            args.Handled = true;
        }
        else if (args.Key == Key.OemBackslash && args.KeyModifiers == primary && WorkspaceView.IsVisible)
        {
            RunAsync(ToggleSplitAsync);
            args.Handled = true;
        }
        else if (args.Key == Key.OemComma && args.KeyModifiers == primary)
        {
            OpenSettings(SettingsCategory.Appearance);
            args.Handled = true;
        }
        else if (args.Key == Key.Tab && args.KeyModifiers == KeyModifiers.Shift &&
            WorkspaceView.IsVisible && !AgentGraphHost.IsVisible && ReferenceEquals(ProjectPane.SelectedItem, ChatTab))
        {
            args.Handled = true;
            if (!_working && Project is not null && !IsOpeningChat && ModePicker.IsEnabled)
            {
                var modes = ComposerModes(ComposerProfile.Kind, worktree: false, multiFolder: Project?.IsMultiFolder == true);
                var current = Array.IndexOf(modes, ComposerMode);
                var next = modes[(current + 1) % modes.Length];
                ChangeMode(next);
            }
        }
        else if (args.Key == Key.Enter && (args.KeyModifiers == KeyModifiers.None || args.KeyModifiers == primary) &&
            PromptInput.IsKeyboardFocusWithin)
        {
            RunAsync(SendAsync);
            args.Handled = true;
        }
    }

    private async Task ShowPaletteAsync(bool projectsOnly)
    {
        var canCreate = Project is not null && !IsOpeningChat;
        var index = new CommandPaletteIndex(_workspace, ActiveSession, (false, canCreate));
        var mod = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        index.AddCommand("AddProject");
        index.AddCommand("Preferences", mod + ",");
        index.AddCommand("AgentGraph");
        index.AddCommand("DotPersonalDot");
        if (!projectsOnly)
            index.AddDotConversations(_personalDot.Conversations);
        index.AddCommand("ChatHistory");
        if (canCreate)
        {
            index.AddCommand("ChatDetails", mod + "I");
            index.AddCommand("SplitView", mod + "\\");
            if (Project?.IsMultiFolder != true)
                index.AddCommand("NewWorktreeChat");
            index.AddCommand("SendContext");
        }
        var dialog = new CommandPaletteDialog(index, projectsOnly);
        var choice = await dialog.ShowDialog(this);
        if (choice is null)
        {
            return;
        }

        if (choice.Command is { } command)
        {
            switch (command)
            {
                case "NewWorktreeChat":
                    await ShowNewWorktreeAsync(Project?.Root);
                    break;
                case "ChatHistory":
                    await ShowHistoryAsync();
                    break;
                case "AddProject":
                    await AddProjectAsync();
                    break;
                case "SplitView":
                    await ToggleSplitAsync();
                    break;
                case "ChatDetails":
                    ShowWorkspaceScreen();
                    SetChatDetailsOpen(!SidePanel.IsVisible);
                    break;
                case "AgentGraph":
                    ShowAgentGraph();
                    break;
                case "DotPersonalDot":
                    ShowPersonalDot();
                    break;
                case "Preferences":
                    OpenSettings(SettingsCategory.Appearance);
                    break;
                case "SendContext" when Chat is { } chat:
                    await ShowContextHandoffAsync(chat);
                    break;
            }
            return;
        }

        if (choice.DotConversation is { } dotConversation)
        {
            ShowPersonalDot();
            _personalDot.Select(dotConversation);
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
        if (Project is null || ComposerMode == mode || Chat is { CanSend: false } ||
            !ComposerModes(ComposerProfile.Kind, Chat?.WorktreeAvailable == true, Project.IsMultiFolder).Contains(mode))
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
                if (choice != 0 || Chat is not { } chat || !await chat.RefreshWorktreeAsync(_lifetime.Token))
                {
                    return;
                }
            }

            await SaveComposerSelectionAsync(ComposerProfile, mode);
        });
    }

    private async Task OpenWorktreeAsync()
    {
        if (Chat is { } chat && (!chat.HasWorktree || await chat.RefreshWorktreeAsync(_lifetime.Token)))
        {
            await OpenProjectFolderAsync(chat.WorkingDirectory);
        }
    }

    private async Task OpenProjectFolderAsync(string path)
    {
        if (_workspace.Find(path) is { IsMultiFolder: true } project)
        {
            await ManageFoldersAsync(project);
            return;
        }
        var folder = new DirectoryInfo(path);
        if (!await Launcher.LaunchDirectoryInfoAsync(folder))
        {
            throw new AgentBackendException("worktree_open_failed", "The folder could not be opened.");
        }
    }

    private async Task RemoveWorktreeAsync()
    {
        if (Chat is not { WorktreeAvailable: true, IsWritable: true, IsRunning: false } chat || LeadActive(chat.Session.Id))
        {
            return;
        }

        var title = UiText.Get("RemoveWorktree");
        var message = UiText.Format("RemoveWorktreeConfirmation", chat.WorkingDirectory);
        var cancel = UiText.Get("CancelAction");
        var choice = await ChoiceDialog.ShowDangerAsync(this, (title, message), title, cancel);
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

        var session = chat.Worktree;
        var review = await _merge.ReviewAsync(chat.Root, session, _lifetime.Token);
        var dialog = new WorktreeReviewDialog(_merge, review, chat.IsWritable);
        if (!await dialog.ShowDialog(this))
        {
            return;
        }

        await chat.EnsureWritableAsync(_lifetime.Token);
        var request = (session, review, (Func<bool>)(() => !FilePane.IsDirty && chat.IsWritable));
        try
        {
            await _merge.ApplyAsync(chat.Root, request, _lifetime.Token);
        }
        finally
        {
            RefreshWorktreeChanges(chat, invalidate: true);
        }
    }

    private Task SendAsync() => SendAsync(null);

    private async Task SendAsync((string Command, string Prompt)? preview, ChatAttachment[]? previewAttachments = null)
    {
        var text = preview?.Command ?? PromptInput.Text ?? string.Empty;
        if (Project is not { } project || IsOpeningChat || Chat is { CanCompose: false } ||
            string.IsNullOrWhiteSpace(text) && ComposerAttachments.Count == 0)
        {
            return;
        }

        if (preview is null && await TrySendLeadAsync(text))
        {
            return;
        }

        if (text.Trim() == "/clear")
        {
            PromptInput.Text = null;
            await NewSessionAsync();
            return;
        }

        var profile = ComposerProfile;
        if (_previewDirectory is null && profile.Kind == BackendKind.OpenAi && BackendProfile.ParseEndpoint(profile.Endpoint) is null)
        {
            WorkspaceError.Text = UiText.Get("OpenAiConfigure");
            WorkspaceError.IsVisible = true;
            OpenSettings(SettingsCategory.Providers);
            return;
        }

        if (_previewDirectory is null && profile.Kind == BackendKind.OpenAi && string.IsNullOrWhiteSpace(profile.Model))
        {
            await EditModelAsync();
            return;
        }

        var scope = ComposerScope;
        var attachments = preview is null ? ComposerAttachments.ToArray() : previewAttachments ?? [];
        if (attachments.Any(attachment => attachment.Image is not null) && profile.Kind == BackendKind.OpenAi && !profile.Vision)
        {
            WorkspaceError.Text = UiText.Get("AttachmentUnsupported");
            WorkspaceError.IsVisible = true;
            return;
        }

        var mode = ComposerMode;
        var draft = preview is null ? text : PromptInput.Text ?? string.Empty;
        var chat = Chat;
        if (chat is null || chat.IsDraft)
        {
            if (chat?.AutoApprovalRevocationPending == true)
            {
                WorkspaceError.Text = UiText.Get("ChatAutoApproveSaveFailed");
                WorkspaceError.IsVisible = true;
                return;
            }
            var pending = chat?.Session;
            chat = await OpenDraftCoreAsync(project, (profile, mode, draft), (pending?.RolePreset, null, pending));
        }
        if (scope != ComposerScope && _attachments.Remove(scope, out var draftAttachments))
        {
            _attachments[ComposerScope] = draftAttachments;
            RenderAttachments();
        }

        if (_previewDirectory is not null)
        {
            chat.SetMcpConsent(false);
        }
        else if (!chat.IsRunning && chat.NeedsMcpConsent(mode))
        {
            var disabled = chat.Session.Options.DisabledServers;
            var names = string.Join(", ", chat.Configuration.Servers.Where(name => !disabled.Contains(name, StringComparer.Ordinal)));
            var message = UiText.Format("AllowMcpMessage", names);
            var title = UiText.Get("McpServers");
            var choice = await ChoiceDialog.ShowAsync(this, (title, message), UiText.Get("Approve"), UiText.Get("SkipMcp"));
            if (choice < 0)
            {
                return;
            }

            chat.SetMcpConsent(choice == 0);
        }

        if (_previewDirectory is null && !await RequestUnityDiagnosticsAsync(chat, mode))
        {
            return;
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

        var options = chat.Session.Options;
        var submission = new ChatSubmission(text, profile, mode)
        {
            Attachments = attachments, Options = options, PresentationPrompt = preview?.Prompt
        };
        if (chat.HasBackgroundWork && chat.RestartsBackend(submission))
        {
            var warning = (UiText.Get("StopBackgroundTasks"), UiText.Get("StopBackgroundTasksMessage"));
            if (await ChoiceDialog.ShowDangerAsync(this, warning, UiText.Get("StopAndContinue"), UiText.Get("CancelAction")) != 0)
            {
                return;
            }

            submission = submission with { AllowBackgroundRestart = true };
        }

        if (preview is null)
        {
            await RememberModelAsync(profile);
        }

        if (chat.Start(submission, _lifetime.Token, autoMerge))
        {
            if (preview is null)
            {
                _attachments.Remove(scope);
                _attachments.Remove(ComposerScope);
                PromptInput.Text = null;
                chat.Draft = null;
                _emptyDrafts[project.Root] = null;
                _drafts[chat.Session.Id] = string.Empty;
                ScheduleDraftSave();
            }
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

        BeginWork();
        try
        {
            RenderChat();
            await chat.EnsureWritableAsync(token);
            var session = chat.Worktree;
            var request = (session, review, (Func<bool>)(() => !_closing && FilePane.CanMerge && AutoMergeEnabled(chat)));
            await _merge.ApplyAsync(chat.Root, request, token);
        }
        finally
        {
            EndWork();
            if (!_closing)
            {
                RenderChat();
            }
        }
    }

    private async void RunAsync(Func<Task> operation)
    {
        if (_working || _closing)
        {
            return;
        }

        BeginWork();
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
        catch (AgentBackendException error)
        {
            WorkspaceError.Text = ChatTranscript.ErrorMessage(error.Code);
            WorkspaceError.IsVisible = true;
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
        finally
        {
            EndWork();
            if (!_closing)
            {
                RenderWorkspace();
            }
        }
    }

    private void BeginWork()
    {
        _working = true;
        var generation = ++_busyGeneration;
        DispatcherTimer.RunOnce(() =>
        {
            if (_working && !_closing && generation == _busyGeneration)
            {
                _busyVisible = true;
                RenderWorkspace();
            }
        }, BusyRevealDelay);
    }

    private void EndWork()
    {
        _working = false;
        _busyVisible = false;
        _busyGeneration++;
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

        ProjectRows.IsEnabled = !_busyVisible;
        UpdateSidebarCounts();
        RenderChat();
    }

    private ProjectNavigationRow CreateProjectRow(string root)
    {
        var row = new ProjectNavigationRow(root);
        row.ProjectRequested += () => RunAsync(() => SelectProjectAsync(root));
        row.BranchRequested += () => _ = ReadMainBranchAsync(row);
        row.SessionMenu = session => _workspace.Find(root) is { } project ? SessionTabMenu(project, session) : new ContextMenu();
        row.WorktreeRequested += (id, action) => RunAsync(() => WorktreeActionAsync(root, id, action));
        row.RemoveRequested += () => RunAsync(() => RemoveProjectAsync(root));
        row.SessionRequested += id => RunAsync(() => SelectSessionAsync(root, id));
        row.DeleteRequested += id => RunAsync(() => DeleteSessionAsync(root, id));
        row.NewWorktreeRequested += () => RunAsync(() => ShowNewWorktreeAsync(root));
        row.OpenFolderRequested += () => RunAsync(() => OpenProjectFolderAsync(root));
        row.NewChatRequested += () => RunAsync(async () =>
        {
            await SelectProjectAsync(root);
            if (WorkspacePaths.Equal(Project?.Root, root))
            {
                await _selectionLoad;
                await NewSessionAsync();
            }
        });
        row.ProjectSettingsRequested += () => OpenProjectSettingsFor(root);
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
        var selected = WorkspacePaths.Equal(project.Root, _workspace.SelectedProject);
        row.Update(project, _chats.Find, (selected, _attentionOnly, _unreadTabs));
        if (_worktreeChanges is { Review: { } review } state && project.SelectedSession == state.Id)
        {
            row.SetChanges(state.Id, review);
        }
    }

    private void OnChatChanged(ProjectChat chat) => OnChatChanged(chat, trim: true);

    private void OnChatChanged(ProjectChat chat, bool trim)
    {
        if (_closing)
        {
            return;
        }

        TrackTabStatus(chat);
        if (_workspace.Find(chat.Root) is { } project && _rows.TryGetValue(chat.Root, out var row))
        {
            RenderRow(project, row);
        }

        UpdateSidebarCounts();
        UpdateRestartAvailability();
        RefreshAgentGraph(chat);
        RefreshSplit(chat);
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
            ProjectLocation.Text = project?.IsMultiFolder == true ? $"{project.Folders.Count} folders · Manage folders" : project?.Root;
            OpenProjectFolderItem.Header = project?.IsMultiFolder == true ? "Manage folders…" : UiText.Get("OpenFolder");
            ToolTip.SetTip(ProjectTitle, project?.Root);
            ProjectHeader.IsVisible = project is not null && !AgentGraphHost.IsVisible;
            ChatHeaderActions.IsVisible = ReferenceEquals(ProjectPane.SelectedItem, ChatTab);
            EmptyWorkspacePane.IsVisible = project is null && !AgentGraphHost.IsVisible;
            EmptyChatPane.IsVisible = chat is null;
            ActiveChatPane.ChatLanding.IsVisible = chat is { Transcript.Lines.Count: 0, IsRunning: false } &&
                LeadState(chat)?.Requests.Count is not > 0;
            ProjectPane.IsVisible = project is not null && !AgentGraphHost.IsVisible;
            ChatPane.IsVisible = chat is not null && !IsOpeningChat;
            var fileRoot = chat is { HasWorktree: true, WorktreeAvailable: false } ? null
                : chat?.WorkingDirectory ?? project?.Root;
            var previewUnavailable = _previewDirectory is not null && StartFile == "unavailable" &&
                ReferenceEquals(ProjectPane.SelectedItem, FilesTab);
            var visibleRoot = IsOpeningChat || previewUnavailable ? null : fileRoot;
            FilePane.SetRoot(visibleRoot, project?.Name, project?.Folders);
            FilePane.IsEnabled = !_busyVisible && !IsOpeningChat;
            AddProjectButton.IsEnabled = !_busyVisible;
            EmptyWorkspaceAction.IsEnabled = !_busyVisible;
            PaletteButton.IsEnabled = !_busyVisible;
            PreferencesButton.IsEnabled = !_busyVisible;
            UpdateRestartAvailability();
            ProjectRows.IsEnabled = !_busyVisible;
            ProjectActionsButton.IsEnabled = !_busyVisible;
            HistoryButton.IsEnabled = !_busyVisible;
            PreviewScenariosButton.IsEnabled = !_busyVisible && !IsOpeningChat;
            ConfigurationButton.IsEnabled = !_busyVisible;
            SettingsButton.IsEnabled = !_busyVisible;
            UpdateNewChatActions();
            EmptyChat.Text = UiText.Get(IsOpeningChat ? "LoadingChat" : "NoChatOpen");
            EmptyChatHint.Text = chat is null && !IsOpeningChat ? UiText.Get("NoChatHint") : null;
            EmptyChatActions.IsVisible = chat is null && !IsOpeningChat;
            RenderSessionTabs(project);
            UpdateScreenChrome();
            PresentPlanReview(chat);
            UpdateDetailsVisibility();
            UpdateSplitLayout();
            RenderStatusBar(project, chat);
            RenderComposer(project, chat);
            RenderDelegationBar(chat);
            RenderLeadAgent(chat);
            RefreshWorktreeChanges(chat);
            RenderChatDetails(chat);
            RefreshAgentGraph(chat);

            if (project is null || chat is null)
            {
                Interaction.Children.Clear();
                InteractionCard.IsVisible = false;
                ActiveChatPane.ShownApproval = null;
                ActiveChatPane.UpdateActivity(null, false, _ => { });
                RenderTranscript(null);
                return;
            }

            UpdateChatControls(chat);
            RenderTranscript(chat.Transcript);
            RenderInteraction(ActiveChatPane, chat);
        }
        finally
        {
            _rendering = false;
        }
    }

    private void UpdateNewChatActions()
    {
        var canCreate = !_busyVisible && !IsOpeningChat && Project is not null;
        NewChatButton.IsVisible = Project is not null;
        NewChatButton.IsEnabled = canCreate;
        NewRoleButton.IsVisible = NewChatButton.IsVisible;
        NewRoleButton.IsEnabled = canCreate;
    }

    private void UpdateChatControls(ProjectChat chat)
    {
        UpdateChatControls(ActiveChatPane, chat);
    }

    private void UpdateChatControls(ChatPaneView pane, ProjectChat chat)
    {
        var editable = !_busyVisible && chat.CanSend && !chat.IsRunning;
        pane.WorktreeBar.IsVisible = !chat.IsDraft;
        RenderDraftWorktree(pane, chat);
        var unavailable = chat.HasWorktree && !chat.WorktreeAvailable;
        pane.WorktreeBar.Classes.Set("unavailable", unavailable);
        pane.WorktreeIcon.Data = unavailable ? IconGeometry.CircleAlert : chat.HasWorktree ? IconGeometry.GitBranch : IconGeometry.Folder;
        pane.WorktreeStatus.Text = chat.WorktreeAvailable ? chat.Session.WorktreeBranch ?? GitWorktrees.Branch(chat.Session.Id)
            : UiText.Get(unavailable ? "WorktreeUnavailable" : "MainProjectFolder");
        pane.WorktreePath.Text = unavailable ? null
            : chat.HasWorktree ? Path.GetRelativePath(chat.Root, chat.WorkingDirectory) : PathDisplay.Shorten(chat.WorkingDirectory);
        ToolTip.SetTip(pane.WorktreeStatus, chat.WorkingDirectory);
        pane.OpenWorktreeButton.IsVisible = !unavailable;
        pane.OpenWorktreeButton.IsEnabled = !_busyVisible;
        pane.ReviewWorktreeButton.IsVisible = chat.WorktreeAvailable;
        pane.ReviewWorktreeButton.IsEnabled = !_busyVisible && !chat.IsRunning;
        pane.RemoveWorktreeButton.IsVisible = chat.WorktreeAvailable;
        pane.RemoveWorktreeButton.IsEnabled = editable;
        pane.AutoMergeOptions.IsVisible = chat.WorktreeAvailable && !pane.ComposerCard.Classes.Contains("compact-pane");
        pane.WorktreeActions.IsVisible = !unavailable;
        var defaultLabel = UiText.Get(_workspace.Preferences.AutoMerge ? "AutoMergeDefaultOn" : "AutoMergeDefaultOff");
        if (pane.AutoMergePicker.ItemsSource is not string[] previousChoices || previousChoices[0] != defaultLabel)
        {
            pane.AutoMergeLabel.Text = UiText.Get("AutoMergeLabel");
            pane.AutoMergePicker.ItemsSource = new[] { defaultLabel, UiText.Get("AutoMergeOn"), UiText.Get("AutoMergeOff") };
        }

        pane.AutoMergePicker.SelectedIndex = (int)chat.Session.AutoMerge;
        pane.AutoMergePicker.IsEnabled = editable;
    }

    private async void SendPending(ProjectChat chat, PendingMessage item)
    {
        try
        {
            if (item.Unconfirmed)
            {
                var warning = (UiText.Get("RetryUnconfirmed"), UiText.Get("DeliveryUnknown"));
                if (await ChoiceDialog.ShowDangerAsync(this, warning, UiText.Get("Send"), UiText.Get("CancelAction")) != 0)
                {
                    return;
                }
            }
            await chat.SendPendingAsync(item, async () =>
            {
                var prompt = (UiText.Get("InterruptQuestion"), UiText.Get("InterruptReason"));
                var choice = await ChoiceDialog.ShowDangerAsync(this, prompt, UiText.Get("StopAndSend"), UiText.Get("CancelAction"));
                return choice == 0;
            });
        }
        catch (OperationCanceledException) when (_closing)
        {
        }
        catch (Exception)
        {
            WorkspaceError.Text = UiText.Get("DeliveryUnknown");
            WorkspaceError.IsVisible = true;
        }
    }

    private void RenderInteraction(ChatPaneView pane, ProjectChat chat)
    {
        pane.UpdateActivity(chat, _workspace.Preferences.ShowReasoning, item => SendPending(chat, item));
        var interaction = pane.Interaction;
        var cardHost = pane.InteractionCard;
        cardHost.Classes.Set("error", false);
        cardHost.Classes.Set("question", chat.Approval is not null && interaction.Children.FirstOrDefault() is QuestionCard);
        if (chat.Approval is { Call.IsPlanReview: true })
        {
            interaction.Children.Clear();
            pane.ShownApproval = null;
            cardHost.IsVisible = false;
            return;
        }

        if (chat.Approval is { } approval)
        {
            if (ReferenceEquals(pane, ActiveChatPane))
            {
                HideComposerSuggestions();
            }
            cardHost.IsVisible = true;
            if (!ReferenceEquals(approval, pane.ShownApproval) || interaction.Children.Count == 0)
            {
                var cached = _requestCards.TryGetValue(approval, out var entry);
                if (!cached)
                {
                    var context = RequestContextFor(chat);
                    var (request, tone) = RequestCards.Create(approval, context);
                    entry = Tuple.Create(request, tone);
                    _requestCards.Add(approval, entry);
                }

                var view = entry!.Item1;
                if (view.Parent is Panel previous)
                {
                    previous.Children.Remove(view);
                }

                interaction.Children.Clear();
                interaction.Children.Add(view);
                cardHost.Classes.Set("attention", entry.Item2 is "attention" or "info");
                cardHost.Classes.Set("plan", entry.Item2 == "plan");
                cardHost.Classes.Set("question", entry.Item2 == "question");
                pane.ShownApproval = approval;
                if (!cached)
                {
                    Motion.EnterFromBelow(cardHost);
                }
            }

            return;
        }

        interaction.Children.Clear();
        cardHost.Classes.Set("attention", false);
        cardHost.Classes.Set("plan", false);
        pane.ShownApproval = null;
        cardHost.IsVisible = !chat.CanSend;
        if (chat.CanSend)
        {
            RenderProviderRecovery(pane, chat);
            return;
        }

        var label = chat.HasWorktree && !chat.WorktreeAvailable ? "WorktreeUnavailable"
            : chat.BlockingLease is null ? "LeaseLost" : "ReadOnly";
        var card = new RequestCard();
        var text = UiText.Get(label);
        var header = RequestCardParts.Header(IconGeometry.Shield, text, chat.BlockingLease is null ? "warning" : "muted");
        card.SetHeader(header);
        cardHost.Classes.Set("attention", chat.BlockingLease is null);
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var reconnect = new Button { Content = UiText.Get("Reconnect"), IsEnabled = !_busyVisible };
        reconnect.Click += (_, _) => RunAsync(() => chat.ReconnectAsync(_lifetime.Token));
        actions.Children.Add(reconnect);
        if (chat.CanTakeOver)
        {
            var takeover = new Button { Content = UiText.Get("Takeover"), IsEnabled = !_busyVisible };
            takeover.Click += (_, _) => RunAsync(() => chat.TakeoverAsync(_lifetime.Token));
            actions.Children.Add(takeover);
        }

        card.SetActions(actions);
        interaction.Children.Add(card);
    }

    private RequestCardContext RequestContextFor(ProjectChat chat)
    {
        var root = chat.Root;
        return new RequestCardContext(chat.WorkingDirectory, chat.WorktreeAvailable)
        {
            AllowAcceptEdits = ProjectFolderAccess.AllowsAcceptEdits(chat.Session.Profile.Kind, chat.ProjectFolders is not null),
            AlwaysAllow = rule => UpdateProjectAsync(root, project => project with
            {
                AllowRules = project.AllowRules.Contains(rule) ? project.AllowRules : [.. project.AllowRules, rule]
            }),
            ConfirmBypass = async () =>
            {
                var title = UiText.Get("ModeBypassPermissions");
                var message = UiText.Get("BypassPermissionsConfirmation");
                return await ChoiceDialog.ShowDangerAsync(this, (title, message), UiText.Get("Approve"), UiText.Get("CancelAction")) == 0;
            },
            OpenFile = link => RunAsync(() => OpenChatFileAsync(chat, link))
        };
    }

    private void RenderTranscript(ChatTranscript? transcript)
    {
        Messages.Classes.Set("hide-reasoning", !_workspace.Preferences.ShowReasoning);
        var switched = !ReferenceEquals(transcript, _shownTranscript);
        if (switched || (transcript?.Lines.Count ?? 0) < _shownLines)
        {
            Messages.Children.Clear();
            _shownLines = 0;
            _shownTranscript = transcript;
            _restoreTranscriptPosition = transcript is not null;
            JumpToLatestButton.IsVisible = false;
        }

        if (transcript is null)
        {
            return;
        }

        var lines = transcript.Lines;
        if (_shownLines > 0)
        {
            ((ChatMessageView)Messages.Children[_shownLines - 1]).Refresh();
        }

        var updates = transcript.ReadUpdatedRows();
        var grouped = _workspace.Preferences.GroupReadAndSearch;
        var regroupFrom = grouped == _groupedTranscript ? _shownLines : 0;
        _groupedTranscript = grouped;
        for (var index = 0; index < updates.Count; index++)
        {
            regroupFrom = Math.Min(regroupFrom, updates[index]);
            if (updates[index] < _shownLines - 1)
            {
                ((ChatMessageView)Messages.Children[updates[index]]).Refresh();
            }
        }

        var limit = Math.Min(lines.Count, _shownLines + 128);
        var chat = Chat;
        var context = TranscriptContextFor(chat);
        for (var index = _shownLines; index < limit; index++)
        {
            var line = lines[index];
            var view = new ChatMessageView(line, context);
            Messages.Children.Add(view);
            if (!switched && _shownLines > 0)
            {
                Motion.EnterFromBelow(view);
            }
        }

        _shownLines = limit;
        ChatMessageView.GroupRows(Messages.Children, lines, (grouped, regroupFrom, context.Root));
        if (_restoreTranscriptPosition && _shownLines == lines.Count && Chat is { } visible)
        {
            _restoreTranscriptPosition = false;
            var offset = _paneOffsets.GetValueOrDefault(visible.Session.Id);
            ActiveChatPane.Position.Restore(offset);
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

    private Parley.Desktop.Chat.Blocks.TranscriptContext TranscriptContextFor(ProjectChat? chat)
    {
        if (chat is null)
        {
            return new Parley.Desktop.Chat.Blocks.TranscriptContext(null);
        }

        return new Parley.Desktop.Chat.Blocks.TranscriptContext(chat.WorkingDirectory)
        {
            Handoff = cutoff => RunAsync(() => ShowContextHandoffAsync(chat, cutoff)),
            OpenFile = link => RunAsync(() => OpenChatFileAsync(chat, link))
        };
    }

    private bool IsAtTranscriptEnd() =>
        TranscriptScroll.Offset.Y + TranscriptScroll.Viewport.Height >= TranscriptScroll.Extent.Height - 160;

    private void UpdateTranscriptPosition() => JumpToLatestButton.IsVisible =
        _shownLines > 0 && !IsAtTranscriptEnd();

    private async Task OpenChatFileAsync(ProjectChat source, ChatFileLink link)
    {
        if (!ReferenceEquals(source, Chat))
        {
            await SelectSessionAsync(source.Root, source.Session.Id);
            await _selectionLoad;
            if (!ReferenceEquals(source, Chat))
            {
                return;
            }
        }

        try
        {
            if (await FilePane.OpenReferenceAsync(link, this))
            {
                ProjectPane.SelectedItem = FilesTab;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            WorkspaceError.Text = UiText.Get("FileReadFailed");
            WorkspaceError.IsVisible = true;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_closed)
        {
            return;
        }

        args.Cancel = true;
        if (Dialogs.IsOpen)
        {
            Dialogs.Dismiss();
            return;
        }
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

            if (_chats.Values.Any(chat => chat.HasBackgroundWork))
            {
                var text = (UiText.Get("StopBackgroundTasks"), UiText.Get("QuitWithBackgroundTasksMessage"));
                if (await ChoiceDialog.ShowDangerAsync(this, text, UiText.Get("QuitParley"), UiText.Get("CancelAction")) != 0)
                {
                    _restartAfterUpdate = false;
                    return;
                }
            }
        }
        finally
        {
            _working = false;
        }

        _closing = true;
        StopLeadRuns();
        try
        {
            _draftSaveCancellation?.Cancel();
            await _draftSave;
            await _appearanceSave;
            RememberDraft(_shownComposer, PromptInput.Text);
            _selectionCancellation?.Cancel();
            await _selectionLoad;
            var chats = _chats.Values.ToArray();
            var stops = chats.Select(chat => chat.StopSendingAsync());
            await Task.WhenAll(stops);
            for (var index = 0; index < chats.Length; index++)
            {
                var chat = chats[index];
                foreach (var submission in chat.Outbox.Undelivered())
                {
                    RestoreComposerDraft(chat, submission);
                }
            }
            await SaveDraftsAsync();
            _lifetime.Cancel();
            await _personalDot.DisposeAsync();
            await _updateCheck;
            await FinishLeadRunsAsync();
            var disposals = _chats.Values.ToArray().Select(chat => chat.DisposeAsync().AsTask());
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
            _lifetime.Cancel();
            await _personalDot.DisposeAsync();
            FilePane.Dispose();
            _http.Dispose();
            _lifetime.Dispose();
            if (_previewDirectory is { } preview)
            {
                try
                {
                    Directory.Delete(preview, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning($"Parley preview directory cleanup failed: {error.Message}");
                }
            }

            _closed = true;
            Close();
        }
    }
}
