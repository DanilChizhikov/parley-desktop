using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed class ProjectNavigationRow : StackPanel
{
    private readonly Border _card = new();
    private readonly Button _expand = new() { Width = 20, Height = 20, MinHeight = 0, Padding = new Thickness(0) };
    private readonly LineIcon _chevron = new() { Data = IconGeometry.ChevronRight, Width = 14, Height = 14 };
    private readonly Button _project = new();
    private readonly MenuItem _remove = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _dot = new();
    private readonly TextBlock _status = new() { FontSize = Typography.Small };
    private readonly TextBlock _detail = new() { FontSize = Typography.Small, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _sessions = new() { Spacing = 1, Margin = new Thickness(18, 2, 0, 4) };
    private readonly Dictionary<Guid, (Button Button, Border Status, Button Delete)> _buttons = [];

    internal string Root { get; }

    private IReadOnlyList<SavedSession>? _renderedSessions;
    private bool _expanded;

    internal event Action? ProjectRequested;
    internal event Action? RemoveRequested;
    internal event Action<Guid>? SessionRequested;
    internal event Action<Guid>? DeleteRequested;
    internal event Action? ExpansionChanged;

    internal ProjectNavigationRow(string root)
    {
        Root = root;
        Spacing = 0;
        _detail.Classes.Add("muted");
        _status.Classes.Add("muted");
        _dot.Classes.Add("status-dot");
        var metadata = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _dot, _status, _detail } };
        var labels = new StackPanel { Spacing = 1, Children = { _title, metadata } };
        _project.Content = labels;
        _project.Classes.Add("quiet");
        _project.Classes.Add("navigation");
        _project.Padding = new Thickness(2, 6, 8, 6);
        _project.Click += (_, _) => ProjectRequested?.Invoke();
        ToolTip.SetTip(_project, root);

        _remove.Header = UiText.Get("RemoveProject");
        var trash = new LineIcon { Data = IconGeometry.Trash, Width = 15, Height = 15, StrokeWidth = 1.5 };
        _remove.Icon = trash;
        _remove.Classes.Add("danger");
        _remove.Click += (_, _) => RemoveRequested?.Invoke();
        _project.ContextMenu = new ContextMenu { Items = { _remove } };

        _expand.Content = _chevron;
        _expand.Classes.Add("quiet");
        _expand.Classes.Add("row-expander");
        _expand.HorizontalContentAlignment = HorizontalAlignment.Center;
        _expand.VerticalAlignment = VerticalAlignment.Top;
        _expand.Margin = new Thickness(4, 8, 2, 0);
        _expand.CornerRadius = new CornerRadius(4);
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        var rotation = new Avalonia.Animation.TransformOperationsTransition
        {
            Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180)
        };
        _chevron.Transitions = [rotation];
        _chevron.Classes.Add("muted");
        _expand.Click += (_, _) =>
        {
            _expanded = !_expanded;
            ExpansionChanged?.Invoke();
        };

        Grid.SetColumn(_project, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*"), Children = { _expand, _project } };
        _card.Child = header;
        _card.Classes.Add("project-row");
        Children.Add(_card);
        Children.Add(_sessions);
    }

    internal void Expand() => _expanded = true;

    internal void Update(WorkspaceProject project, Func<Guid, ProjectChat?> find, bool selected)
    {
        var hasSessions = project.Sessions.Count > 0;
        _expand.Opacity = hasSessions ? 1 : 0;
        _expand.IsHitTestVisible = hasSessions;
        var wasVisible = _sessions.IsVisible;
        _sessions.IsVisible = hasSessions && _expanded;
        _chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(_expanded ? "rotate(90deg)" : "rotate(0deg)");
        var expansion = UiText.Format(_expanded ? "CollapseProject" : "ExpandProject", project.Name);
        ToolTip.SetTip(_expand, expansion);
        AutomationProperties.SetName(_expand, expansion);
        _title.Text = project.Name;
        _card.Classes.Set("selected", selected);
        AutomationProperties.SetName(_project, project.Name);
        AutomationProperties.SetItemStatus(_project, selected ? UiText.Get("CurrentProject") : string.Empty);
        var chat = project.SelectedSession is { } active ? find(active) : null;
        var running = project.Sessions.Any(session => find(session.Id)?.IsRunning == true);
        _remove.IsEnabled = !running;
        var status = running ? ProjectStatus.Running : chat?.Status ?? ProjectStatus.Idle;
        _status.Text = UiText.Get("Status" + status);
        SetStatus(_dot, status);

        var saved = project.Sessions.FirstOrDefault(session => session.Id == project.SelectedSession);
        var mode = chat?.Session.NextMode ?? saved?.NextMode ?? saved?.Mode ?? project.DraftMode;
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

        if (!ReferenceEquals(_renderedSessions, project.Sessions))
        {
            RenderSessions(project.Sessions);
        }

        if (!wasVisible)
        {
            Motion.EnterFromAbove(_sessions);
        }

        for (var index = 0; index < project.Sessions.Count; index++)
        {
            var id = project.Sessions[index].Id;
            var row = _buttons[id];
            row.Delete.IsVisible = find(id)?.IsRunning != true;
            var current = selected && id == project.SelectedSession;
            row.Button.Classes.Set("selected", current);
            var sessionStatus = find(id)?.Status ?? ProjectStatus.Idle;
            SetStatus(row.Status, sessionStatus);
            var statusText = UiText.Get("Status" + sessionStatus);
            var itemStatus = current ? $"{UiText.Get("CurrentSession")} · {statusText}" : statusText;
            AutomationProperties.SetItemStatus(row.Button, itemStatus);
        }
    }

    private static void SetStatus(Border dot, ProjectStatus status)
    {
        dot.Classes.Set("success", false);
        dot.Classes.Set("info", status == ProjectStatus.Running);
        dot.Classes.Set("pulse", status == ProjectStatus.Running);
        dot.Classes.Set("warning", status is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited);
        dot.Classes.Set("danger", status == ProjectStatus.Error);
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
            var status = new Border();
            status.Classes.Add("status-dot");
            Grid.SetColumn(title, 1);
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { status, title } };
            var button = new Button { Content = content };
            button.Classes.Add("quiet");
            button.Classes.Add("navigation");
            button.Classes.Add("session-row");
            button.Click += (_, _) => SessionRequested?.Invoke(session.Id);
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            Grid.SetColumnSpan(button, 2);
            var delete = CreateDeleteButton(session.Id);
            Grid.SetColumn(delete, 1);
            var item = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { button, delete } };
            item.Classes.Add("session-item");
            _buttons.Add(session.Id, (button, status, delete));
            _sessions.Children.Add(item);
        }
    }

    private Button CreateDeleteButton(Guid id)
    {
        var deleteLabel = UiText.Get("DeleteChat");
        var delete = LineIcon.CompactButton(IconGeometry.Trash, deleteLabel);
        delete.Classes.Add("danger");
        delete.Classes.Add("session-delete");
        delete.Click += (_, args) =>
        {
            args.Handled = true;
            DeleteRequested?.Invoke(id);
        };
        return delete;
    }
}
