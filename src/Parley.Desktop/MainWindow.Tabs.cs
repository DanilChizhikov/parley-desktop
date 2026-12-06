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

    private readonly Dictionary<Guid, (Border Tab, Border Status, LoadingSpinner Spinner, string Label)> _sessionTabs = [];
    private readonly Dictionary<Guid, ProjectStatus> _tabStatuses = [];
    private readonly HashSet<Guid> _activeTabs = [];
    private readonly HashSet<Guid> _unreadTabs = [];
    private IReadOnlyList<SavedSession>? _shownTabs;
    private Guid? _selectedTab;

    private void RenderSessionTabs(WorkspaceProject? project)
    {
        if (ReferenceEquals(project?.Sessions, _shownTabs))
        {
            if (project?.SelectedSession != _selectedTab)
            {
                SelectSessionTab(project?.SelectedSession);
            }

            return;
        }

        _shownTabs = project?.Sessions;
        _selectedTab = project?.SelectedSession;
        if (_selectedTab is { } selected)
        {
            _unreadTabs.Remove(selected);
        }

        SessionTabs.Children.Clear();
        _sessionTabs.Clear();
        if (project is not null)
        {
            for (var index = 0; index < project.Sessions.Count; index++)
            {
                var session = project.Sessions[index];
                if (session.IsOpen)
                {
                    AddSessionTab(project, session);
                }
            }
        }

        SessionTabsScroll.IsVisible = SessionTabs.Children.Count > 0;
    }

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
        var status = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3) };
        status.Classes.Add("tab-status");
        var spinner = new LoadingSpinner { Width = 11, Height = 11, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        var indicator = new Panel { Width = 11, VerticalAlignment = VerticalAlignment.Center, Children = { status, spinner } };
        var close = LineIcon.CompactButton(IconGeometry.Close, UiText.Format("CloseSessionTab", label));
        close.Classes.Add("chat-tab-close");
        close.Click += (_, args) =>
        {
            args.Handled = true;
            RunAsync(() => CloseSessionAsync(project, session.Id));
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { indicator, title, close } };
        var tab = new Border { Child = content };
        tab.Classes.Add("chat-tab");
        tab.Classes.Set("selected", session.Id == project.SelectedSession);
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
        _sessionTabs.Add(session.Id, (tab, status, spinner, label));
        if (session.Id == project.SelectedSession)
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
        closeOthers.IsEnabled = project.Sessions.Any(other => other.IsOpen && other.Id != session.Id);
        closeOthers.Click += (_, _) => RunAsync(() => CloseOtherSessionsAsync(project, session.Id));
        var close = new MenuItem { Header = UiText.Get("CloseTab"), Icon = MenuIcon(IconGeometry.Close) };
        close.Click += (_, _) => RunAsync(() => CloseSessionAsync(project, session.Id));
        var separator = new Separator();
        return new ContextMenu { Items = { duplicate, handoff, summarize, separator, closeOthers, close } };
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
        var state = chat?.Status ?? ProjectStatus.Idle;
        var unread = _unreadTabs.Contains(id);
        var running = state == ProjectStatus.Running;
        tab.Spinner.IsVisible = running;
        tab.Status.IsVisible = !running;
        tab.Status.Classes.Set("info", unread && !running);
        tab.Status.Classes.Set("warning", state is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        tab.Status.Classes.Set("danger", state == ProjectStatus.Error);
        var marked = running || unread || state is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited or ProjectStatus.Error;
        if (tab.Spinner.Parent is Control indicator)
        {
            indicator.IsVisible = marked;
        }
        var label = unread && state == ProjectStatus.Idle ? UiText.Get("UnreadReply") : UiText.Get("Status" + state);
        var profile = chat?.Session.Profile.DisplayName ??
            Project?.Sessions.FirstOrDefault(session => session.Id == id)?.Profile.DisplayName;
        var tip = profile is null ? $"{tab.Label} · {label}" : $"{tab.Label}\n{profile} · {label}";
        ToolTip.SetTip(tab.Tab, tip);
        AutomationProperties.SetItemStatus(tab.Tab, label);
    }

    private async Task CloseOtherSessionsAsync(WorkspaceProject project, Guid keep)
    {
        project = _workspace.Find(project.Root) ?? project;
        var others = project.Sessions.Where(session => session.IsOpen && session.Id != keep).ToArray();
        if (others.Length == 0 || project.SelectedSession != keep && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var running = others.Select(session => _chats.Find(session.Id)).OfType<ProjectChat>().Where(chat => chat.IsRunning).ToArray();
        if (running.Length > 0)
        {
            var title = UiText.Get("CloseOtherTabs");
            var message = UiText.Get("CloseRunningChatMessage");
            var choice = await ChoiceDialog.ShowAsync(this, (title, message), UiText.Get("StopTask"), UiText.Get("CancelAction"));
            if (choice != 0)
            {
                return;
            }
        }

        await UpdateProjectAsync(project.Root, current =>
        {
            var sessions = current.Sessions.Select(session => session.Id == keep ? session : session with { IsOpen = false }).ToArray();
            return current with { Sessions = sessions, SelectedSession = keep };
        });
        for (var index = 0; index < running.Length; index++)
        {
            running[index].ClearQueue();
            running[index].Cancel(false);
        }

        for (var index = 0; index < others.Length; index++)
        {
            _unreadTabs.Remove(others[index].Id);
        }

        RestoreSelectedChat();
    }

    private async Task CloseSessionAsync(WorkspaceProject project, Guid id)
    {
        project = _workspace.Find(project.Root) ?? project;
        if (project.SelectedSession == id && !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var chat = _chats.Find(id);
        if (chat?.IsRunning == true)
        {
            var title = UiText.Get("CloseRunningChat");
            var message = UiText.Get("CloseRunningChatMessage");
            var choice = await ChoiceDialog.ShowAsync(this, (title, message), UiText.Get("StopTask"), UiText.Get("CancelAction"));
            if (choice != 0)
            {
                return;
            }

            chat.ClearQueue();
            chat.Cancel(false);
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
        if (Project is not { } project)
        {
            return Task.CompletedTask;
        }

        var tabs = project.Sessions.Where(session => session.IsOpen).ToArray();
        if (tabs.Length == 0)
        {
            return Task.CompletedTask;
        }

        var index = Array.FindIndex(tabs, session => session.Id == project.SelectedSession);
        var next = index < 0 ? 0 : (index + direction + tabs.Length) % tabs.Length;
        return SelectSessionAsync(project.Root, tabs[next].Id);
    }
}
