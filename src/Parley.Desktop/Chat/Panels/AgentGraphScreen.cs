using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Panels;

internal sealed class AgentGraphScreen : Grid
{
    private readonly AgentGraphCanvas _canvas = new();
    private readonly StackPanel _list = new() { Spacing = 4, Margin = new Thickness(16) };
    private readonly ContentControl _details = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _heading = Typography.Text(null, "label");
    private readonly Button _graph;
    private readonly Button _listButton;
    private readonly Button _all;
    private readonly Button _running;
    private readonly Button _review;
    private readonly ScrollViewer _listScroll;
    private IReadOnlyList<AgentNode> _nodes = [];
    private TranscriptContext _context = new(null);
    private string? _selected;
    private string _filter = "all";
    private bool _showList;

    internal event Action? Closed;
    internal event Action? OpenWindow;
    internal event Action<Guid>? OpenChat;
    internal event Action<AgentNode, StackPanel>? AddActions;

    internal AgentGraphScreen()
    {
        _graph = ModeButton("GraphMode", () => ShowList(false));
        _listButton = ModeButton("ListMode", () => ShowList(true));
        _all = ModeButton("AllFilter", () => Filter("all"));
        _running = ModeButton("RunningGraphFilter", () => Filter("running"));
        _review = ModeButton("ReviewGraphFilter", () => Filter("review"));
        var window = LineIcon.Button(IconGeometry.External, UiText.Get("OpenAgentsWindow"));
        window.Click += (_, _) => OpenWindow?.Invoke();
        var close = LineIcon.Button(IconGeometry.Close, UiText.Get("CloseDetails"));
        close.Click += (_, _) => Closed?.Invoke();
        _heading.TextTrimming = TextTrimming.CharacterEllipsis;
        _heading.VerticalAlignment = VerticalAlignment.Center;
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _graph, _listButton } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _all, _running, _review, window, close } };
        SetColumn(_heading, 1);
        SetColumn(actions, 2);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8,
            Margin = new Thickness(8, 0), Children = { modes, _heading, actions } };
        _listScroll = new ScrollViewer { Content = _list, IsVisible = false };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,280"), Children = { _canvas, _listScroll } };
        var details = new Border { Padding = new Thickness(14), Child = new ScrollViewer { Content = _details } };
        details.Classes.Add("graph-details");
        SetColumn(details, 1);
        body.Children.Add(details);
        RowDefinitions = new RowDefinitions("42,*");
        SetRow(body, 1);
        Children.Add(header);
        Children.Add(body);
        SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 660;
            body.ColumnDefinitions[1].Width = new GridLength(compact ? 204 : 280);
            _heading.IsVisible = !compact;
            _all.IsVisible = !compact || _filter != "all";
        };
        _canvas.NodeSelected += id => Select(id);
        ShowList(false);
    }

    internal void Show(string title, IReadOnlyList<AgentNode> nodes, TranscriptContext context)
    {
        _nodes = nodes;
        _context = context;
        _heading.Text = UiText.Format("GraphHeading", title, nodes.Count);
        _running.Content = UiText.Format("RunningGraphFilter", nodes.Count(node => node.Status == ToolRunStatus.Running));
        _review.Content = UiText.Format("ReviewGraphFilter", nodes.Count(node => node.Delegation == DelegationStatus.AwaitingReview));
        if (!nodes.Any(node => node.Id == _selected))
        {
            _selected = nodes.FirstOrDefault()?.Id;
        }
        Render();
    }

    private void ShowList(bool show)
    {
        _showList = show;
        _graph.Classes.Set("selected", !show);
        _listButton.Classes.Set("selected", show);
        _canvas.IsVisible = !show;
        _listScroll.IsVisible = show;
        Render();
    }

    private void Filter(string value)
    {
        _filter = value;
        Render();
    }

    private bool Matches(AgentNode node) => _filter switch
    {
        "running" => node.Status == ToolRunStatus.Running,
        "review" => node.Delegation == DelegationStatus.AwaitingReview,
        _ => true,
    };

    private void Select(string id)
    {
        _selected = id;
        Render();
    }

    private void Render()
    {
        _all.IsVisible = _heading.IsVisible || _filter != "all";
        _all.Classes.Set("selected", _filter == "all");
        _running.Classes.Set("selected", _filter == "running");
        _review.Classes.Set("selected", _filter == "review");
        if (_showList)
        {
            _list.Children.Clear();
            var positions = AgentGraphLayout.Layout(_nodes);
            var ordered = _nodes;
            for (var index = 0; index < ordered.Count; index++)
            {
                var node = ordered[index];
                var name = Typography.Text(node.Title, "label");
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var status = Typography.Text(UiText.Get(node.StatusKey), "caption");
                var provider = new ProviderBadge(node.Provider, small: true);
                SetColumn(name, 1);
                SetColumn(status, 2);
                var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6,
                    Children = { provider, name, status } };
                var item = new Button
                {
                    Content = content, Opacity = Matches(node) ? 1 : 0.35,
                    Margin = new Thickness(positions.GetValueOrDefault(node.Id).X / 18, 0, 0, 0)
                };
                item.Classes.AddRange(["quiet", "navigation"]);
                item.Classes.Set("selected", node.Id == _selected);
                item.Click += (_, _) => Select(node.Id);
                _list.Children.Add(item);
            }
        }
        else
        {
            _canvas.Show(_nodes, _selected, Matches);
        }

        var selected = _nodes.FirstOrDefault(node => node.Id == _selected);
        if (selected is null)
        {
            _details.Content = Typography.Text(UiText.Get("EmptyDetails"), "caption");
            return;
        }
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(AgentDetailsView.Create(selected, _context));
        if (selected.SessionId is { } session)
        {
            var open = new Button { Content = UiText.Get("OpenGraphChat") };
            open.Click += (_, _) => OpenChat?.Invoke(session);
            panel.Children.Add(open);
        }
        AddActions?.Invoke(selected, panel);
        _details.Content = panel;
    }

    private static Button ModeButton(string resource, Action action)
    {
        var button = new Button { Content = UiText.Get(resource) };
        button.Classes.AddRange(["quiet", "compact", "graph-switch"]);
        button.Click += (_, _) => action();
        return button;
    }
}
