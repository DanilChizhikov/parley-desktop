using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Shell;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private static readonly int[] HandoffCounts = [10, 25, 50];

    private readonly Dictionary<Guid, (Border Tab, StatusGlyph Status, ProviderBadge Provider, TextBlock Unread, string Label)> _sessionTabs = [];
    private readonly Dictionary<Guid, ProjectStatus> _tabStatuses = [];
    private readonly HashSet<Guid> _activeTabs = [];
    private readonly HashSet<Guid> _unreadTabs = [];
    private IReadOnlyList<(WorkspaceProject Project, SavedSession Session)> _shownTabs = [];
    private Guid? _selectedTab;

    private void RenderSessionTabs(WorkspaceProject? project)
    {
        var open = OpenTabs();
        if (open.Length == _shownTabs.Count && open.Select(tab => tab.Session).SequenceEqual(_shownTabs.Select(tab => tab.Session)))
        {
            if (project?.SelectedSession != _selectedTab)
            {
                SelectSessionTab(project?.SelectedSession);
            }

            return;
        }

        _shownTabs = open;
        _selectedTab = project?.SelectedSession;
        if (_selectedTab is { } selected)
        {
            _unreadTabs.Remove(selected);
        }

        SessionTabs.Children.Clear();
        _sessionTabs.Clear();
        for (var index = 0; index < open.Length; index++)
        {
            var (owner, session) = open[index];
            AddSessionTab(owner, session);
        }

        SessionTabsScroll.IsVisible = SessionTabs.Children.Count > 0;
    }

    private (WorkspaceProject Project, SavedSession Session)[] OpenTabs() =>
        _workspace.Projects.SelectMany(project => project.Sessions.Where(session => session.IsOpen)
            .Select(session => (project, session))).ToArray();

    private void SelectSessionTab(Guid? selected)
    {
        _selectedTab = selected;
        foreach (var (id, entry) in _sessionTabs)
        {
            entry.Tab.Classes.Set("selected", id == selected);
        }

        if (selected is not { } current)
        {
            return;
        }

        _unreadTabs.Remove(current);
        UpdateTabStatus(current);
        if (_sessionTabs.TryGetValue(current, out var tab))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => tab.Tab.BringIntoView());
        }
    }

    private void AddSessionTab(WorkspaceProject project, SavedSession session)
    {
        var label = CommandPaletteIndex.SessionLabel(session);
        var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 168 };
        title.Classes.Add("chat-tab-title");
        var status = new StatusGlyph();
        var provider = new ProviderBadge((session.NextProfile ?? session.Profile).Kind, small: true);
        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Format("CloseSessionTab", label));
        close.Classes.Add("chat-tab-close");
        close.Click += (_, args) =>
        {
            args.Handled = true;
            RunAsync(() => CloseSessionAsync(project, session.Id));
        };
        var unread = Typography.Text("●", "info caption tab-unread");
        unread.HorizontalAlignment = HorizontalAlignment.Center;
        unread.VerticalAlignment = VerticalAlignment.Center;
        unread.IsHitTestVisible = false;
        var tail = new Panel { Width = 18, Children = { close, unread } };
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6,
            Children = { status, provider, title, tail } };
        Grid.SetColumn(provider, 1);
        Grid.SetColumn(title, 2);
        Grid.SetColumn(tail, 3);
        var tab = new Border { Child = content };
        tab.Classes.Add("chat-tab");
        tab.Classes.Set("selected", session.Id == _selectedTab);
        AutomationProperties.SetName(tab, label);
        tab.PointerReleased += (_, args) =>
        {
            if (args.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
            {
                RunAsync(() => SelectSessionAsync(project.Root, session.Id));
            }
            else if (args.InitialPressMouseButton == Avalonia.Input.MouseButton.Middle)
            {
                RunAsync(() => CloseSessionAsync(project, session.Id));
            }
        };
        tab.ContextMenu = SessionTabMenu(project, session);
        SessionTabs.Children.Add(tab);
        _sessionTabs.Add(session.Id, (tab, status, provider, unread, label));
        if (session.Id == _selectedTab)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => tab.BringIntoView());
        }

        UpdateTabStatus(session.Id);
    }

    private ContextMenu SessionTabMenu(WorkspaceProject project, SavedSession session)
    {
        var duplicate = new MenuItem { Header = UiText.Get("DuplicateChat"), Icon = MenuIcon(IconGeometry.Copy) };
        duplicate.Click += (_, _) => RunAsync(async () =>
        {
            await SelectSessionAsync(project.Root, session.Id);
            await _selectionLoad;
            if (Chat is { IsRunning: false } source && source.Session.Id == session.Id)
            {
                await CreateRelatedChatAsync(source, "DuplicateChat");
            }
        });
        var handoff = new MenuItem { Header = UiText.Get("SendContextToNewTab"), Icon = MenuIcon(IconGeometry.ArrowUpRight) };
        var profiles = _workspace.ProfilesFor(project);
        for (var index = 0; index < profiles.Count; index++)
        {
            var profile = profiles[index];
            var profileItem = new MenuItem { Header = profile.DisplayName };
            for (var countIndex = 0; countIndex < HandoffCounts.Length; countIndex++)
            {
                var count = HandoffCounts[countIndex];
                var recent = new MenuItem { Header = UiText.Format("HandoffLastMessages", count) };
                recent.Click += (_, _) => RunAsync(async () =>
                {
                    await OpenSelectedChatAsync((project.Root, session, null), _lifetime.Token);
                    if (_chats.Find(session.Id) is { } source)
                    {
                        await HandoffRecentAsync(source, profile, count);
                    }
                });
                profileItem.Items.Add(recent);
            }

            handoff.Items.Add(profileItem);
        }

        var summarize = new MenuItem { Header = UiText.Get("SummarizeAndSend"), Icon = MenuIcon(IconGeometry.Sparkles) };
        summarize.Click += (_, _) => RunAsync(async () =>
        {
            await OpenSelectedChatAsync((project.Root, session, null), _lifetime.Token);
            if (_chats.Find(session.Id) is { } source)
            {
                await ShowContextHandoffAsync(source);
            }
        });
        var closeOthers = new MenuItem { Header = UiText.Get("CloseOtherTabs") };
        closeOthers.IsEnabled = OpenTabs().Any(other => other.Session.Id != session.Id);
        closeOthers.Click += (_, _) => RunAsync(() => CloseOtherSessionsAsync(project, session.Id));
        var close = new MenuItem { Header = UiText.Get("CloseTab"), Icon = MenuIcon(IconGeometry.Close) };
        close.Click += (_, _) => RunAsync(() => CloseSessionAsync(project, session.Id));
        var split = new MenuItem { Header = UiText.Get("OpenInSplit"), Icon = MenuIcon(IconGeometry.Columns),
            IsEnabled = Chat is { } active && active.Session.Id != session.Id };
        split.Click += (_, _) => RunAsync(() => OpenInSplitAsync(project, session));
        var separator = new Separator();
        return new ContextMenu { Items = { duplicate, handoff, summarize, split, separator, closeOthers, close } };
    }

    private static LineIcon MenuIcon(Geometry icon) => new() { Data = icon, Width = 15, Height = 15, StrokeWidth = 1.5 };

    private void TrackTabStatus(ProjectChat chat)
    {
        var id = chat.Session.Id;
        var previous = _tabStatuses.GetValueOrDefault(id, ProjectStatus.Idle);
        _tabStatuses[id] = chat.Status;
        if (chat.IsRunning)
        {
            _activeTabs.Add(id);
        }
        else if (_activeTabs.Remove(id) && !ReferenceEquals(chat, Chat) &&
            _workspace.Find(chat.Root)?.Sessions.Any(session => session.Id == id && session.IsOpen) == true)
        {
            _unreadTabs.Add(id);
        }

        UpdateTabStatus(id);
        NotifyChatStatus(chat, previous);
    }

    private void UpdateTabStatus(Guid id)
    {
        if (!_sessionTabs.TryGetValue(id, out var tab))
        {
            return;
        }

        var chat = _chats.Find(id);
        var state = chat?.Status ?? _tabStatuses.GetValueOrDefault(id, ProjectStatus.Idle);
        var unread = _unreadTabs.Contains(id);
        tab.Status.Show(state, done: chat?.LastTurnStatus == Parley.Core.TurnStatus.Completed);
        tab.Unread.IsVisible = unread && state != ProjectStatus.Running;
        var label = unread && state == ProjectStatus.Idle ? UiText.Get("UnreadReply") : UiText.Get("Status" + state);
        var saved = _shownTabs.FirstOrDefault(entry => entry.Session.Id == id).Session;
        var profile = chat?.Session.NextProfile ?? chat?.Session.Profile ?? saved?.NextProfile ?? saved?.Profile;
        tab.Provider.Show(profile?.Kind ?? BackendKind.None);
        var tip = profile is null ? $"{tab.Label} · {label}" : $"{tab.Label}\n{profile.DisplayName} · {label}";
        ToolTip.SetTip(tab.Tab, tip);
        AutomationProperties.SetItemStatus(tab.Tab, label);
    }

    private async Task CloseOtherSessionsAsync(WorkspaceProject project, Guid keep)
    {
        project = _workspace.Find(project.Root) ?? project;
        var others = OpenTabs().Where(tab => tab.Session.Id != keep).ToArray();
        if (others.Length == 0 || Project?.SelectedSession != keep && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var running = others.Select(tab => _chats.Find(tab.Session.Id)).OfType<ProjectChat>().Where(chat => chat.IsRunning).ToArray();
        if (running.Length > 0)
        {
            var title = UiText.Get("CloseOtherTabs");
            var message = UiText.Get("CloseRunningChatMessage");
            var choice = await ChoiceDialog.ShowDangerAsync(this, (title, message), UiText.Get("StopTask"), UiText.Get("CancelAction"));
            if (choice != 0)
            {
                return;
            }
        }

        _workspace = await _store.UpdateAsync(state =>
        {
            var projects = state.Projects.Select(current =>
            {
                var sessions = current.Sessions.Select(session => session.Id == keep || !session.IsOpen
                    ? session : session with { IsOpen = false }).ToArray();
                var selected = WorkspacePaths.Equal(project.Root, current.Root) ? keep : (Guid?)null;
                return current with { Sessions = sessions, SelectedSession = selected };
            }).ToArray();
            return state with { Projects = projects, SelectedProject = project.Root };
        }, _lifetime.Token);
        for (var index = 0; index < running.Length; index++)
        {
            running[index].ClearQueue();
            running[index].Cancel(false);
        }

        for (var index = 0; index < others.Length; index++)
        {
            _unreadTabs.Remove(others[index].Session.Id);
        }

        ClearSplit();
        RestoreSelectedChat();
    }

    private async Task CloseSessionAsync(WorkspaceProject project, Guid id)
    {
        project = _workspace.Find(project.Root) ?? project;
        if (Project?.SelectedSession == id && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var chat = _chats.Find(id);
        if (chat?.RetiredRuntimeQuarantined == true)
        {
            WorkspaceError.Text = UiText.Get("RetiredRuntimeCleanupFailed");
            WorkspaceError.IsVisible = true;
            return;
        }
        if (chat is { IsRunning: true } or { HasBackgroundWork: true })
        {
            var title = UiText.Get("CloseRunningChat");
            var message = UiText.Get(chat.IsRunning ? "CloseRunningChatMessage" : "StopBackgroundTasksMessage");
            var choice = await ChoiceDialog.ShowDangerAsync(this, (title, message), UiText.Get("StopTask"), UiText.Get("CancelAction"));
            if (choice != 0)
            {
                return;
            }

            chat.ClearQueue();
            chat.Cancel(false);
            await chat.StopBackgroundWorkAsync();
        }

        if (chat?.RetiredRuntimeQuarantined == true)
        {
            WorkspaceError.Text = UiText.Get("RetiredRuntimeCleanupFailed");
            WorkspaceError.IsVisible = true;
            return;
        }
        await UpdateProjectAsync(project.Root, current =>
        {
            var sessions = current.Sessions.Select(session => session.Id == id ? session with { IsOpen = false } : session).ToArray();
            var selected = current.SelectedSession == id ? sessions.LastOrDefault(session => session.IsOpen)?.Id : current.SelectedSession;
            return current with { Sessions = sessions, SelectedSession = selected };
        });
        _unreadTabs.Remove(id);
        RestoreSelectedChat();
    }

    private Task SelectAdjacentTabAsync(int direction)
    {
        var tabs = OpenTabs();
        if (tabs.Length == 0)
        {
            return Task.CompletedTask;
        }

        var index = Array.FindIndex(tabs, tab => tab.Session.Id == Project?.SelectedSession);
        var next = index < 0 ? 0 : (index + direction + tabs.Length) % tabs.Length;
        return SelectSessionAsync(tabs[next].Project.Root, tabs[next].Session.Id);
    }
}
