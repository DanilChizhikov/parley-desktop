using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    private const double SplitterWidth = 6;
    private const double MinimumDetailsWidth = 180;
    private const double MaximumDetailsWidth = 560;
    private const double MinimumGraphWidth = 260;
    private const double DefaultDetailsWidth = 280;
    private const double CompactDetailsWidth = 204;

    private readonly AgentGraphCanvas _canvas = new() { CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(0) };
    private readonly StackPanel _list = new() { Spacing = 4, Margin = new Thickness(16) };
    private readonly ContentControl _details = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
    private readonly TextBlock _emptyDetails = Typography.Text(UiText.Get("EmptyDetails"), "caption");
    private readonly ScrollViewer _detailsScroll;
    private readonly ColumnDefinition _canvasColumn = new(GridLength.Star);
    private readonly ColumnDefinition _detailsColumn = new(new GridLength(DefaultDetailsWidth));
    private readonly Grid _body;
    private readonly GridSplitter _splitter;
    private double _preferredDetailsWidth;
    private bool _resizingDetails;
    private double? _dragStartWidth;
    private double? _keyboardStartWidth;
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
    internal event Action<double>? DetailsWidthChanged;

    internal AgentGraphScreen(double preferredDetailsWidth = 0)
    {
        _preferredDetailsWidth = NormalizeDetailsWidth(preferredDetailsWidth);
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
        _detailsScroll = new ScrollViewer { Content = _details };
        _emptyDetails.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyDetails.VerticalAlignment = VerticalAlignment.Center;
        _emptyDetails.TextAlignment = TextAlignment.Center;
        _emptyDetails.TextWrapping = TextWrapping.Wrap;
        var details = new Border { Padding = new Thickness(14), Child = new Grid { Children = { _detailsScroll, _emptyDetails } } };
        details.Classes.Add("graph-details");
        _splitter = new GridSplitter
        {
            Width = SplitterWidth, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Cursor = new Cursor(StandardCursorType.SizeWestEast), Focusable = true
        };
        AutomationProperties.SetName(_splitter, UiText.Get("ResizeAgentDetails"));
        ToolTip.SetTip(_splitter, UiText.Get("ResizeAgentDetailsHelp"));
        _splitter.AddHandler(Thumb.DragStartedEvent, (_, _) =>
        {
            _resizingDetails = true;
            _dragStartWidth = _detailsColumn.Width.Value;
        }, RoutingStrategies.Bubble, true);
        _splitter.AddHandler(Thumb.DragCompletedEvent, (_, _) =>
        {
            _resizingDetails = false;
            var start = _dragStartWidth;
            _dragStartWidth = null;
            CompleteDetailsResize(start);
        }, RoutingStrategies.Bubble, true);
        _splitter.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key is Key.Left or Key.Right) _keyboardStartWidth ??= _detailsColumn.Width.Value;
        }, RoutingStrategies.Tunnel, true);
        _splitter.AddHandler(KeyUpEvent, (_, args) =>
        {
            if (args.Key is Key.Left or Key.Right) CompleteKeyboardResize();
        }, RoutingStrategies.Bubble, true);
        _splitter.LostFocus += (_, _) => CompleteKeyboardResize();
        _splitter.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (args.ClickCount == 2 && args.GetCurrentPoint(_splitter).Properties.IsLeftButtonPressed)
            {
                args.Handled = true;
                _resizingDetails = false;
                _dragStartWidth = _keyboardStartWidth = null;
                SaveDetailsWidth(reset: true);
            }
        }, RoutingStrategies.Tunnel);
        SetColumn(_splitter, 1);
        SetColumn(details, 2);
        _body = new Grid { ColumnDefinitions = new ColumnDefinitions { _canvasColumn, new ColumnDefinition(new GridLength(SplitterWidth)), _detailsColumn },
            Children = { _canvas, _listScroll, _splitter, details } };
        RowDefinitions = new RowDefinitions("42,*");
        SetRow(_body, 1);
        Children.Add(header);
        Children.Add(_body);
        _body.SizeChanged += (_, _) => FitDetailsWidth();
        SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 660;
            _heading.IsVisible = !compact;
            _all.IsVisible = !compact || _filter != "all";
        };
        _canvas.NodeSelected += id => Select(id);
        ShowList(false);
    }

    internal void SetPreferredDetailsWidth(double width)
    {
        width = NormalizeDetailsWidth(width);
        if (width == _preferredDetailsWidth) return;
        _preferredDetailsWidth = width;
        FitDetailsWidth();
    }

    private static double NormalizeDetailsWidth(double width) => double.IsFinite(width) && width > 0
        ? Math.Clamp(width, MinimumDetailsWidth, MaximumDetailsWidth) : 0;

    private void FitDetailsWidth()
    {
        if (_resizingDetails || _body.Bounds.Width <= SplitterWidth || !double.IsFinite(_body.Bounds.Width)) return;
        var available = _body.Bounds.Width - SplitterWidth;
        var graphMinimum = Math.Min(MinimumGraphWidth, available * .55);
        var maximum = Math.Min(MaximumDetailsWidth, available - graphMinimum);
        var minimum = Math.Min(MinimumDetailsWidth, maximum);
        _canvasColumn.MinWidth = graphMinimum;
        _detailsColumn.MinWidth = 0;
        _detailsColumn.MaxWidth = maximum;
        _detailsColumn.MinWidth = minimum;
        var preferred = _preferredDetailsWidth > 0 ? _preferredDetailsWidth : _body.Bounds.Width < 660 ? CompactDetailsWidth : DefaultDetailsWidth;
        _detailsColumn.Width = new GridLength(Math.Clamp(preferred, minimum, maximum));
        _splitter.IsEnabled = maximum - minimum > 1;
    }

    private void CompleteKeyboardResize()
    {
        var start = _keyboardStartWidth;
        _keyboardStartWidth = null;
        CompleteDetailsResize(start);
    }

    private void CompleteDetailsResize(double? start)
    {
        if (start is { } before && Math.Abs(_detailsColumn.Width.Value - before) > .5)
            SaveDetailsWidth();
        else
            FitDetailsWidth();
    }

    private void SaveDetailsWidth(bool reset = false)
    {
        var width = reset ? 0 : NormalizeDetailsWidth(_detailsColumn.Width.Value);
        if (width == _preferredDetailsWidth)
        {
            FitDetailsWidth();
            return;
        }
        _preferredDetailsWidth = width;
        FitDetailsWidth();
        DetailsWidthChanged?.Invoke(width);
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
        _emptyDetails.IsVisible = selected is null;
        _detailsScroll.IsVisible = selected is not null;
        if (selected is null)
        {
            _details.Content = null;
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
