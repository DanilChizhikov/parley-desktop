using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed class ProjectNavigationRow : StackPanel
{
    private static readonly StreamGeometry CollapsedIcon = StreamGeometry.Parse("M 4,2 L 9,7 L 4,12 L 3,11 L 7,7 L 3,3 Z");
    private static readonly StreamGeometry ExpandedIcon = StreamGeometry.Parse("M 2,4 L 7,9 L 12,4 L 11,3 L 7,7 L 3,3 Z");

    internal string Root { get; }
    private readonly Button _expand = new() { Width = 28, MinHeight = 32, Padding = new Thickness(0) };
    private readonly PathIcon _chevron = new() { Width = 10, Height = 10 };
    private readonly Button _project = new();
    private readonly MenuItem _remove = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = 11 };
    private readonly TextBlock _detail = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _sessions = new() { Spacing = 2, Margin = new Thickness(28, 2, 0, 2) };
    private readonly Dictionary<Guid, (Button Button, TextBlock Status)> _buttons = [];
    private IReadOnlyList<SavedSession>? _renderedSessions;
    private (Guid? Selected, Guid? Active, ProjectStatus Status, bool Running) _sessionState;
    private bool _expanded;

    internal event Action? ProjectRequested;
    internal event Action? RemoveRequested;
    internal event Action<Guid>? SessionRequested;
    internal event Action? ExpansionChanged;

    internal ProjectNavigationRow(string root)
    {
        Root = root;
        Spacing = 2;
        _detail.Classes.Add("muted");
        var metadata = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 4 };
        Grid.SetColumn(_detail, 1);
        metadata.Children.Add(_status);
        metadata.Children.Add(_detail);

        var labels = new StackPanel { Spacing = 2, Children = { _title, metadata } };
        _project.Content = labels;
        _project.Classes.Add("quiet");
        _project.Classes.Add("navigation");
        _project.Click += (_, _) => ProjectRequested?.Invoke();
        ToolTip.SetTip(_project, root);

        _remove.Header = UiText.Get("RemoveProject");
        _remove.Click += (_, _) => RemoveRequested?.Invoke();
        _project.ContextMenu = new ContextMenu { Items = { _remove } };

        _expand.Content = _chevron;
        _expand.Classes.Add("quiet");
        _expand.HorizontalContentAlignment = HorizontalAlignment.Center;
        _expand.VerticalAlignment = VerticalAlignment.Center;
        _expand.Click += (_, _) =>
        {
            _expanded = !_expanded;
            ExpansionChanged?.Invoke();
        };

        Grid.SetColumn(_project, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*"), Children = { _expand, _project } };
        Children.Add(header);
        Children.Add(_sessions);
    }

    internal void Expand() => _expanded = true;

    internal void Update(WorkspaceProject project, ProjectChat? chat, bool selected)
    {
        var hasSessions = project.Sessions.Count > 0;
        _expand.IsVisible = hasSessions;
        _sessions.IsVisible = hasSessions && _expanded;
        _chevron.Data = _expanded ? ExpandedIcon : CollapsedIcon;
        var expansion = UiText.Format(_expanded ? "CollapseProject" : "ExpandProject", project.Name);
        ToolTip.SetTip(_expand, expansion);
        AutomationProperties.SetName(_expand, expansion);
        _title.Text = project.Name;
        _project.Classes.Set("selected", selected);
        AutomationProperties.SetName(_project, project.Name);
        AutomationProperties.SetItemStatus(_project, selected ? UiText.Get("CurrentProject") : string.Empty);
        var running = chat?.IsRunning == true;
        _remove.IsEnabled = !running;
        var status = chat?.Status ?? ProjectStatus.Idle;
        SetStatus(_status, status);

        var saved = project.Sessions.FirstOrDefault(session => session.Id == project.SelectedSession);
        var mode = chat?.Session.Mode ?? saved?.Mode ?? PermissionMode.Manual;
        var detail = "· " + UiText.Get("Mode" + mode);
        if (chat is { Configuration.Servers.Count: > 0 })
        {
            var connected = chat.McpStatuses.Values.Count(server => server.State == McpServerState.Ready);
            detail += " · " + UiText.Format("McpBadge", $"{connected}/{chat.Configuration.Servers.Count}");
        }

        _detail.Text = detail;
        AutomationProperties.SetHelpText(_project, $"{_status.Text} {detail}");
        if (!_sessions.IsVisible)
        {
            return;
        }

        var sessionState = (Selected: selected ? project.SelectedSession : null, Active: chat?.Session.Id, Status: status, Running: running);
        if (!ReferenceEquals(_renderedSessions, project.Sessions))
        {
            RenderSessions(project.Sessions);
        }
        else if (_sessionState == sessionState)
        {
            return;
        }

        _sessionState = sessionState;
        for (var index = 0; index < project.Sessions.Count; index++)
        {
            var id = project.Sessions[index].Id;
            var row = _buttons[id];
            var current = id == sessionState.Selected;
            row.Button.IsEnabled = !running || id == sessionState.Active;
            row.Button.Classes.Set("selected", current);
            SetStatus(row.Status, id == sessionState.Active ? status : ProjectStatus.Idle);
            var itemStatus = current ? $"{UiText.Get("CurrentSession")} · {row.Status.Text}" : row.Status.Text;
            AutomationProperties.SetItemStatus(row.Button, itemStatus);
        }
    }

    private void RenderSessions(IReadOnlyList<SavedSession> sessions)
    {
        _renderedSessions = sessions;
        _sessions.Children.Clear();
        _buttons.Clear();
        for (var index = sessions.Count - 1; index >= 0; index--)
        {
            var session = sessions[index];
            var label = CommandPaletteIndex.SessionLabel(session);
            var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var status = new TextBlock { FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(status, 1);
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { title, status } };
            var button = new Button { Content = content, Padding = new Thickness(8, 3) };
            button.Classes.Add("quiet");
            button.Classes.Add("navigation");
            button.Click += (_, _) => SessionRequested?.Invoke(session.Id);
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            _buttons.Add(session.Id, (button, status));
            _sessions.Children.Add(button);
        }
    }

    private static void SetStatus(TextBlock text, ProjectStatus status)
    {
        text.Text = UiText.Get("Status" + status);
        text.Classes.Set("muted", status is ProjectStatus.Idle or ProjectStatus.None);
        text.Classes.Set("info", status == ProjectStatus.Running);
        text.Classes.Set("warning", status is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        text.Classes.Set("danger", status == ProjectStatus.Error);
    }
}
