using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<Guid, (Button Button, Border Status)> _sessionTabs = [];
    private readonly HashSet<Guid> _activeTabs = [];
    private readonly HashSet<Guid> _unreadTabs = [];
    private IReadOnlyList<SavedSession>? _shownTabs;
    private Guid? _selectedTab;

    private void RenderSessionTabs(WorkspaceProject? project)
    {
        if (ReferenceEquals(project?.Sessions, _shownTabs) && project?.SelectedSession == _selectedTab)
        {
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
                if (!session.IsOpen)
                {
                    continue;
                }

                var label = CommandPaletteIndex.SessionLabel(session);
                var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
                var status = new Border();
                status.Classes.Add("tab-status");
                var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { status, text } };
                var open = new Button { Content = content, MaxWidth = 174, Padding = new Thickness(6, 4) };
                open.Classes.Add("quiet");
                LineIcon.Label(open, label);
                open.Click += (_, _) => RunAsync(() => SelectSessionAsync(project.Root, session.Id));
                var closeIcon = new LineIcon { Data = IconGeometry.Close, Width = 12, Height = 12 };
                var close = new Button { Content = closeIcon, Width = 24, Padding = new Thickness(0) };
                close.Classes.Add("quiet");
                close.Classes.Add("icon");
                LineIcon.Label(close, UiText.Format("CloseSessionTab", label));
                close.Click += (_, _) => RunAsync(() => CloseSessionAsync(project, session.Id));
                var duplicate = new MenuItem { Header = UiText.Get("DuplicateChat") };
                duplicate.Click += (_, _) => RunAsync(async () =>
                {
                    await SelectSessionAsync(project.Root, session.Id);
                    await _selectionLoad;
                    if (Chat is { IsRunning: false } source && source.Session.Id == session.Id)
                    {
                        await CreateRelatedChatAsync(source, "DuplicateChat");
                    }
                });
                var closeOthers = new MenuItem { Header = UiText.Get("CloseOtherTabs") };
                closeOthers.IsEnabled = project.Sessions.Any(other => other.IsOpen && other.Id != session.Id);
                closeOthers.Click += (_, _) => RunAsync(() => CloseOtherSessionsAsync(project, session.Id));
                var handoff = new MenuItem { Header = UiText.Get("SendContext") };
                handoff.Click += (_, _) => RunAsync(async () =>
                {
                    await OpenSelectedChatAsync((project.Root, session, null), _lifetime.Token);
                    if (_chats.Find(session.Id) is { } source)
                    {
                        await ShowContextHandoffAsync(source);
                    }
                });
                open.ContextMenu = new ContextMenu { Items = { duplicate, handoff, closeOthers } };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { open, close } };
                var tab = new Border { Child = buttons };
                tab.Classes.Add("session-tab");
                tab.Classes.Set("selected", session.Id == project.SelectedSession);
                SessionTabs.Children.Add(tab);
                _sessionTabs.Add(session.Id, (open, status));
                UpdateTabStatus(session.Id);
            }
        }

        SessionTabsScroll.IsVisible = SessionTabs.Children.Count > 0;
    }

    private void TrackTabStatus(ProjectChat chat)
    {
        var id = chat.Session.Id;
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
    }

    private void UpdateTabStatus(Guid id)
    {
        if (!_sessionTabs.TryGetValue(id, out var tab))
        {
            return;
        }

        var state = _chats.Find(id)?.Status ?? ProjectStatus.Idle;
        var unread = _unreadTabs.Contains(id);
        tab.Status.Classes.Set("info", state == ProjectStatus.Running || unread);
        tab.Status.Classes.Set("warning", state is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        tab.Status.Classes.Set("danger", state == ProjectStatus.Error);
        var label = unread && state == ProjectStatus.Idle ? UiText.Get("UnreadReply") : UiText.Get("Status" + state);
        AutomationProperties.SetItemStatus(tab.Button, label);
    }

    private async Task CloseOtherSessionsAsync(WorkspaceProject project, Guid keep)
    {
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
