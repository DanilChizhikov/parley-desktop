using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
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
        SessionTabs.Children.Clear();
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
                var text = new TextBlock { Text = label, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
                var open = new Button { Content = text, MaxWidth = 174 };
                open.Classes.Add("quiet");
                open.Classes.Add("navigation");
                open.Classes.Set("selected", session.Id == project.SelectedSession);
                ToolTip.SetTip(open, label);
                open.Click += (_, _) => RunAsync(() => SelectSessionAsync(project.Root, session.Id));
                var close = new Button { Content = "×", Padding = new Thickness(6, 2) };
                close.Classes.Add("quiet");
                AutomationProperties.SetName(close, UiText.Format("CloseSessionTab", label));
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
                open.ContextMenu = new ContextMenu { Items = { duplicate } };
                SessionTabs.Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { open, close } });
            }
        }

        SessionTabsScroll.IsVisible = SessionTabs.Children.Count > 0;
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
