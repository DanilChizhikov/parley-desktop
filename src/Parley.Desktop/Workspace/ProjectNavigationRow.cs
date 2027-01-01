using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed class ProjectNavigationRow : StackPanel
{
    private readonly Border _card = new();
    private readonly Button _expand = new() { Width = 20, Height = 20, MinHeight = 0, Padding = new Thickness(0) };
    private readonly LineIcon _chevron = new() { Data = IconGeometry.ChevronRight, Width = 14, Height = 14 };
    private readonly Button _project = new();
    private readonly MenuItem _remove = new();
    private readonly MenuItem _worktreeItem = new();
    private readonly MenuItem _folderItem = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly StatusGlyph _dot = new();
    private readonly TextBlock _detail = new() { FontSize = Typography.Caption, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _sessions = new() { Spacing = 3, Margin = new Thickness(4, 0, 0, 4) };
    private readonly Dictionary<Guid, (Grid Row, Button Button, StatusGlyph Status, ProviderBadge Provider, Button Delete, TextBlock Meta)> _buttons = [];
    private readonly Dictionary<Border, (Guid[] Ids, TextBlock Added, TextBlock Removed)> _groups = [];
    private readonly Button _newWorktree = new();

    internal string Root { get; }

    private IReadOnlyList<SavedSession>? _renderedSessions;
    private bool _expanded;
    private string? _mainBranch;
    private bool _readingBranch;
    private TextBlock? _branchLabel;

    internal event Action? ProjectRequested;
    internal event Action? RemoveRequested;
    internal event Action<Guid>? SessionRequested;
    internal event Action<Guid>? DeleteRequested;
    internal event Action? ExpansionChanged;
    internal event Action? NewWorktreeRequested;
    internal event Action? NewChatRequested;
    internal event Action? OpenFolderRequested;
    internal event Action? ProjectSettingsRequested;
    internal event Action<Guid, string>? WorktreeRequested;
    internal event Action? BranchRequested;
    internal Func<SavedSession, ContextMenu>? SessionMenu { get; set; }

    internal ProjectNavigationRow(string root)
    {
        Root = root;
        Spacing = 0;
        _detail.Classes.Add("path");
        var metadata = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _dot, _detail } };
        Grid.SetColumn(metadata, 1);
        var labels = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { _title, metadata } };
        _project.Content = labels;
        _project.Classes.Add("quiet");
        _project.Classes.Add("navigation");
        _project.Padding = new Thickness(2, 0, 6, 0);
        _project.Click += (_, _) => ProjectRequested?.Invoke();
        ToolTip.SetTip(_project, root);

        _remove.Header = UiText.Get("RemoveProject");
        var trash = new LineIcon { Data = IconGeometry.Trash, Width = 15, Height = 15, StrokeWidth = 1.5 };
        _remove.Icon = trash;
        _remove.Classes.Add("danger");
        _remove.Click += (_, _) => RemoveRequested?.Invoke();
        var context = new ContextMenu();
        AddMenuItem(context, "NewChat", () => NewChatRequested?.Invoke());
        _worktreeItem.Header = UiText.Get("NewWorktreeChat");
        _worktreeItem.Click += (_, _) => NewWorktreeRequested?.Invoke();
        _folderItem.Click += (_, _) => OpenFolderRequested?.Invoke();
        context.Items.Add(_worktreeItem);
        context.Items.Add(_folderItem);
        AddMenuItem(context, "SettingsProject", () => ProjectSettingsRequested?.Invoke());
        context.Items.Add(new Separator());
        context.Items.Add(_remove);
        _project.ContextMenu = context;

        _expand.Content = _chevron;
        _expand.Classes.Add("quiet");
        _expand.Classes.Add("row-expander");
        _expand.HorizontalContentAlignment = HorizontalAlignment.Center;
        _expand.VerticalAlignment = VerticalAlignment.Center;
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
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), Height = 30, Children = { _expand, _project } };
        _card.Child = header;
        _card.Classes.Add("project-row");
        Children.Add(_card);
        Children.Add(_sessions);
        var add = new LineIcon { Data = IconGeometry.Add, Width = 12, Height = 12 };
        var newLabel = Typography.Text(UiText.Get("NewWorktreeChat"), "small muted");
        _newWorktree.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { add, newLabel } };
        _newWorktree.Classes.AddRange(["quiet", "navigation"]);
        _newWorktree.Click += (_, _) => NewWorktreeRequested?.Invoke();
        Children.Add(_newWorktree);
    }

    internal void Expand() => _expanded = true;

    internal void Update(WorkspaceProject project, Func<Guid, ProjectChat?> find,
        (bool Selected, bool AttentionOnly, IReadOnlySet<Guid> Unread) view)
    {
        var attention = project.Sessions.Any(session => StatusGlyph.NeedsAttention(find(session.Id)?.Status ?? ProjectStatus.Idle));
        IsVisible = !view.AttentionOnly || attention;
        var wasVisible = _sessions.IsVisible;
        var expanded = _expanded || view.AttentionOnly;
        _sessions.IsVisible = expanded && project.Sessions.Count > 0;
        _newWorktree.IsVisible = expanded && !view.AttentionOnly && !project.IsMultiFolder;
        _worktreeItem.IsVisible = !project.IsMultiFolder;
        _folderItem.Header = project.IsMultiFolder ? "Manage folders…" : UiText.Get("OpenFolder");
        _chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(expanded ? "rotate(90deg)" : "rotate(0deg)");
        var expansion = UiText.Format(_expanded ? "CollapseProject" : "ExpandProject", project.Name);
        ToolTip.SetTip(_expand, expansion);
        AutomationProperties.SetName(_expand, expansion);
        _title.Text = project.Name;
        AutomationProperties.SetName(_project, project.Name);
        AutomationProperties.SetItemStatus(_project, view.Selected ? UiText.Get("CurrentProject") : string.Empty);
        var chat = project.SelectedSession is { } active ? find(active) : null;
        var running = project.Sessions.Any(session => find(session.Id)?.IsRunning == true);
        _remove.IsEnabled = !running;
        var status = running ? ProjectStatus.Running : attention ? ProjectStatus.NeedsInput : ProjectStatus.Idle;
        _dot.Show(status);
        _dot.IsVisible = status != ProjectStatus.Idle;
        var connected = chat?.McpStatuses.Values.Count(server => server.State == McpServerState.Ready) ?? 0;
        _detail.Text = project.IsMultiFolder ? $"{project.Folders.Count} folders" :
            UiText.Format("McpBadge", $"{connected}/{chat?.Configuration.Servers.Count ?? 0}");
        if (!_sessions.IsVisible)
        {
            return;
        }

        if (!ReferenceEquals(_renderedSessions, project.Sessions))
        {
            RenderSessions(project.Sessions, find, project.IsMultiFolder);
        }

        if (!wasVisible)
        {
            Motion.EnterFromAbove(_sessions);
        }

        for (var index = 0; index < project.Sessions.Count; index++)
        {
            var session = project.Sessions[index];
            var id = session.Id;
            var row = _buttons[id];
            var currentChat = find(id);
            var profile = currentChat?.Session.NextProfile ?? currentChat?.Session.Profile ?? session.NextProfile ?? session.Profile;
            row.Provider.Show(profile.Kind);
            row.Meta.Text = profile.Model is { Length: > 0 } model ? $"{model} · {Age(session.CreatedAt)}" : Age(session.CreatedAt);
            row.Delete.IsVisible = currentChat?.IsRunning != true;
            var current = view.Selected && id == project.SelectedSession;
            row.Button.Classes.Set("selected", current);
            var sessionStatus = currentChat?.Status ?? ProjectStatus.Idle;
            row.Row.IsVisible = !view.AttentionOnly || StatusGlyph.NeedsAttention(sessionStatus);
            row.Status.Show(sessionStatus, !current && view.Unread.Contains(id), currentChat?.LastTurnStatus == Parley.Core.TurnStatus.Completed);
            var statusText = UiText.Get("Status" + sessionStatus);
            var itemStatus = current ? $"{UiText.Get("CurrentSession")} · {statusText}" : statusText;
            AutomationProperties.SetItemStatus(row.Button, itemStatus);
        }

        foreach (var (card, group) in _groups)
        {
            var sessions = group.Ids;
            card.IsVisible = sessions.Any(id => _buttons[id].Row.IsVisible);
            card.Classes.Set("selected", view.Selected && sessions.Contains(project.SelectedSession ?? Guid.Empty));
        }
    }

    internal void SetMainBranch(string? branch)
    {
        _mainBranch = branch;
        _readingBranch = false;
        if (_branchLabel is not null)
        {
            _branchLabel.Text = branch;
            _branchLabel.IsVisible = !string.IsNullOrWhiteSpace(branch);
        }
    }

    internal void SetChanges(Guid id, WorktreeReview? review)
    {
        foreach (var group in _groups.Values)
        {
            if (!group.Ids.Contains(id))
            {
                continue;
            }

            var statistics = review?.Changes.Where(change => change.Added.HasValue || change.Removed.HasValue).ToArray();
            group.Added.Text = statistics is { Length: > 0 } ? $"+{statistics.Sum(change => (long?)change.Added)}" : null;
            group.Removed.Text = statistics is { Length: > 0 } ? $"−{statistics.Sum(change => (long?)change.Removed)}" : null;
            return;
        }
    }

    private void RenderSessions(IReadOnlyList<SavedSession> sessions, Func<Guid, ProjectChat?> find, bool shared)
    {
        _renderedSessions = sessions;
        _sessions.Children.Clear();
        _buttons.Clear();
        _groups.Clear();
        _branchLabel = null;
        var groups = sessions.Reverse().GroupBy(session => session.WorktreeBranch ??
            (find(session.Id)?.HasWorktree == true || Directory.Exists(GitWorktrees.WorktreeFolder(Root, session.Id))
                ? GitWorktrees.Branch(session.Id) : null));
        foreach (var group in groups)
        {
            var branch = group.Key;
            var symbol = new LineIcon { Data = branch is null ? IconGeometry.Folder : IconGeometry.GitBranch, Width = 13, Height = 13 };
            symbol.Classes.Add("muted");
            var caption = shared ? "Shared chats" : branch ?? UiText.Get("MainFolder");
            var header = Typography.Text(caption, "path");
            header.TextTrimming = TextTrimming.CharacterEllipsis;
            header.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(header, 1);
            var added = Typography.Text(null, "path success");
            var removed = Typography.Text(null, "path danger");
            var diff = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                Children = { added, removed }
            };
            Grid.SetColumn(diff, 2);
            var title = new Grid { Height = 26, Margin = new Thickness(5, 0), ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 7, Children = { symbol, header, diff } };
            var rows = new StackPanel { Spacing = 1, Children = { title } };
            var ids = group.Select(session => session.Id).ToArray();
            title.Background = Brushes.Transparent;
            var menu = new ContextMenu();
            if (branch is null)
            {
                _branchLabel = Typography.Text(_mainBranch, "path");
                _branchLabel.MaxWidth = 96;
                _branchLabel.TextTrimming = TextTrimming.CharacterEllipsis;
                _branchLabel.IsVisible = !string.IsNullOrEmpty(_mainBranch);
                diff.Children.Add(_branchLabel);
                AddMenuItem(menu, "OpenFolder", () => OpenFolderRequested?.Invoke());
                if (!shared && !_readingBranch && _mainBranch is null)
                {
                    _readingBranch = true;
                    BranchRequested?.Invoke();
                }
            }
            else
            {
                var id = ids[0];
                AddMenuItem(menu, "ReviewWorktree", () => WorktreeRequested?.Invoke(id, "ReviewWorktree"));
                AddMenuItem(menu, "OpenFolder", () => WorktreeRequested?.Invoke(id, "OpenFolder"));
                menu.Items.Add(new Separator());
                AddMenuItem(menu, "RemoveWorktree", () => WorktreeRequested?.Invoke(id, "RemoveWorktree"));
                ((MenuItem)menu.Items[3]!).Classes.Add("danger");
            }
            title.ContextMenu = menu;
            foreach (var session in group)
            {
                rows.Children.Add(CreateSessionRow(session));
            }

            var card = new Border { Child = rows };
            card.Classes.Add("worktree-group");
            _groups.Add(card, (ids, added, removed));
            _sessions.Children.Add(card);
        }
    }

    private Grid CreateSessionRow(SavedSession session)
    {
        var label = CommandPaletteIndex.SessionLabel(session);
        var title = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var status = new StatusGlyph();
        var provider = new ProviderBadge(session.Profile.Kind, small: true);
        var meta = Typography.Text(null, "path session-meta");
        meta.MaxWidth = 82;
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(provider, 1);
        Grid.SetColumn(title, 2);
        Grid.SetColumn(meta, 3);
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6,
            Children = { status, provider, title, meta } };
        var button = new Button { Content = content };
        button.Classes.AddRange(["quiet", "navigation", "session-row"]);
        button.Click += (_, _) => SessionRequested?.Invoke(session.Id);
        button.ContextRequested += (_, args) =>
        {
            if (SessionMenu?.Invoke(session) is { } menu)
            {
                menu.Open(button);
                args.Handled = true;
            }
        };
        LineIcon.Label(button, label);
        var delete = CreateDeleteButton(session.Id);
        delete.HorizontalAlignment = HorizontalAlignment.Right;
        var item = new Grid { Children = { button, delete } };
        item.Classes.Add("session-item");
        _buttons.Add(session.Id, (item, button, status, provider, delete, meta));
        return item;
    }

    private static string Age(DateTimeOffset created)
    {
        var age = DateTimeOffset.UtcNow - created;
        return age.TotalDays >= 1 ? $"{(int)age.TotalDays}d" :
            age.TotalHours >= 1 ? $"{(int)age.TotalHours}h" : $"{Math.Max(0, (int)age.TotalMinutes)}m";
    }

    private static void AddMenuItem(ContextMenu menu, string resource, Action invoke)
    {
        var item = new MenuItem { Header = UiText.Get(resource) };
        item.Click += (_, _) => invoke();
        menu.Items.Add(item);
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
