using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class AgentGraphDialog : Window
{
    private readonly TreeView _graph = new();
    private readonly StackPanel _details = new() { Spacing = 8 };
    private readonly Button _open = new() { IsEnabled = false };
    private readonly Dictionary<Guid, (TreeViewItem Branch, TextBlock Label)> _nodes = [];
    private readonly Func<Guid, ProjectChat?> _find;

    internal AgentGraphDialog(IReadOnlyList<SavedSession> sessions, Guid selected, Func<Guid, ProjectChat?> find)
    {
        _find = find;
        Width = 720;
        Height = 465;
        MinWidth = 510;
        MinHeight = 340;
        Title = UiText.Get("AgentGraph");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("dialog");
        AutomationProperties.SetName(_graph, Title);
        var root = selected;
        var ancestors = new HashSet<Guid> { root };
        while (sessions.FirstOrDefault(session => session.Id == root)?.ParentChat is { } parent &&
            sessions.Any(session => session.Id == parent) && ancestors.Add(parent))
        {
            root = parent;
        }

        if (sessions.FirstOrDefault(session => session.Id == root) is { } session)
        {
            _graph.Items.Add(CreateBranch(session, sessions));
        }

        var watched = _nodes.Keys.Select(find).OfType<ProjectChat>().ToArray();
        for (var index = 0; index < watched.Length; index++)
        {
            watched[index].Changed += UpdateNode;
        }

        Closed += (_, _) =>
        {
            for (var index = 0; index < watched.Length; index++)
            {
                watched[index].Changed -= UpdateNode;
            }
        };
        _graph.SelectionChanged += (_, _) => RenderDetails();
        _open.Content = UiText.Get("PaletteOpen");
        _open.Classes.Add("primary");
        _open.Click += (_, _) => OpenSelection();
        _graph.DoubleTapped += (_, _) => OpenSelection();
        var close = new Button { Content = UiText.Get("CloseDialog"), IsCancel = true };
        close.Classes.Add("quiet");
        close.Click += (_, _) => Close();
        var graph = new Border { Child = _graph, Padding = new Thickness(4) };
        graph.Classes.Add("inset");
        var scroll = new ScrollViewer { Content = _details, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1);
        var panes = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), ColumnSpacing = 14, Children = { graph, scroll } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Children = { close, _open } };
        Grid.SetRow(actions, 1);
        Content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 12, Margin = new Thickness(16), Children = { panes, actions } };
        if (_nodes.TryGetValue(selected, out var node))
        {
            _graph.SelectedItem = node.Branch;
        }
        RenderDetails();
    }

    private TreeViewItem CreateBranch(SavedSession session, IReadOnlyList<SavedSession> sessions)
    {
        var title = CommandPaletteIndex.SessionLabel(session);
        var label = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
        var branch = new TreeViewItem { Header = label, Tag = session, IsExpanded = true };
        _nodes.Add(session.Id, (branch, label));
        if (_find(session.Id) is { } chat)
        {
            UpdateNode(chat);
        }

        for (var index = 0; index < sessions.Count; index++)
        {
            var child = sessions[index];
            if (child.ParentChat == session.Id && !_nodes.ContainsKey(child.Id))
            {
                branch.Items.Add(CreateBranch(child, sessions));
            }
        }

        return branch;
    }

    private void UpdateNode(ProjectChat chat)
    {
        var id = chat.Session.Id;
        if (_nodes.TryGetValue(id, out var node))
        {
            var title = CommandPaletteIndex.SessionLabel((SavedSession)node.Branch.Tag!);
            var status = UiText.Get("Status" + chat.Status);
            node.Label.Text = $"{title} · {status}";
        }

        if (_graph.SelectedItem is TreeViewItem { Tag: SavedSession selected } && selected.Id == id)
        {
            RenderDetails();
        }
    }

    private void RenderDetails()
    {
        _details.Children.Clear();
        _open.IsEnabled = _graph.SelectedItem is TreeViewItem { Tag: SavedSession };
        if (_graph.SelectedItem is not TreeViewItem { Tag: SavedSession saved })
        {
            return;
        }

        var chat = _find(saved.Id);
        var title = new TextBlock { Text = CommandPaletteIndex.SessionLabel(saved), TextWrapping = TextWrapping.Wrap };
        title.Classes.Add("heading");
        _details.Children.Add(title);
        var state = chat?.Status ?? ProjectStatus.Idle;
        var profile = saved.NextProfile ?? saved.Profile;
        var subtitle = new TextBlock { Text = $"{profile.DisplayName} · {UiText.Get("Status" + state)}", TextWrapping = TextWrapping.Wrap };
        subtitle.Classes.Add("muted");
        _details.Children.Add(subtitle);
        var conversation = chat?.Transcript.Context();
        if (conversation is null)
        {
            _details.Children.Add(new TextBlock { Text = UiText.Get("AgentGraphOpenTranscript"), TextWrapping = TextWrapping.Wrap });
            return;
        }

        var transcript = ChatMarkdown.Plain(conversation);
        _details.Children.Add(transcript);
    }

    private void OpenSelection()
    {
        if (_graph.SelectedItem is TreeViewItem { Tag: SavedSession selected })
        {
            Close((Guid?)selected.Id);
        }
    }
}
