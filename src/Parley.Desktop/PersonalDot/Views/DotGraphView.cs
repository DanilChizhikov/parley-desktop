using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotGraphView : Grid
{
    private readonly Canvas _nodes = new();
    private readonly Canvas _edges = new() { IsHitTestVisible = false };
    private readonly Border _viewport = new() { ClipToBounds = true, MinHeight = 130, Background = Brushes.Transparent };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _pan = new();
    private readonly TextBlock _zoom = DotUi.Body("100%", "mono muted");
    private readonly TextBlock _subtitle = DotUi.Body("", "muted small");
    private readonly ContentControl _details = new();
    private readonly ContentControl _empty = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _tools;
    private readonly WrapPanel _legend;
    private bool _legendRelay;
    private readonly ScrollViewer _detailsScroll;
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DotGraphEdge>> _incident = new(StringComparer.Ordinal);
    private readonly List<DotGraphEdge> _rootEdges = [];

    private DotGraphLayout _layout = new();
    private IReadOnlyList<DotTaskReport> _tasks = [];
    private DotReportStatus? _reportStatus;
    private string? _rootLabel;
    private string? _rootState;
    private bool Populated => _tasks.Count > 0 || _rootLabel != null;
    private Button? _rootButton;
    private string? _selected;
    private string? _dragNode;
    private Point? _start;
    private IPointer? _dragPointer;
    private Vector _startPan;
    private Point _startNode;
    private bool _draggingNode;
    private bool _moved;
    private bool _fit = true;
    private bool _shown;

    internal DotGraphView()
    {
        RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto");
        RowSpacing = 12;
        var minus = DotUi.Button("ZoomOut", "dot-zoom");
        var plus = DotUi.Button("ZoomIn", "dot-zoom");
        var fit = DotUi.Button("Fit", "dot-zoom");
        var reset = DotUi.Icon("Reset", IconGeometry.Reload);
        _zoom.Width = 48;
        _zoom.FontSize = 11.5;
        _zoom.TextAlignment = TextAlignment.Center;
        _zoom.VerticalAlignment = VerticalAlignment.Center;
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 4, Children = { minus, _zoom, plus, fit, reset } };
        var hint = DotUi.Body(DotUi.Text("GraphHint"), "dot-meta");
        hint.FontSize = 11.5;
        var title = DotUi.Label("GraphTitle", "dot-heading");
        var caption = new StackPanel { Spacing = 4, Children = { title, _subtitle } };
        var badge = DotUi.Tag(DotUi.Text("GraphAsync"));
        badge.VerticalAlignment = VerticalAlignment.Top;
        var heading = DotUi.Row(caption, badge);
        _tools = DotUi.Row(hint, toolbar);
        var head = new StackPanel { Spacing = 12, Children = { heading, _tools } };
        Children.Add(head);

        var transform = new TransformGroup();
        transform.Children.Add(_scale);
        transform.Children.Add(_pan);
        var canvas = new Grid { Children = { _edges, _nodes }, RenderTransform = transform, RenderTransformOrigin = RelativePoint.TopLeft };
        var dots = new DotGrid { IsHitTestVisible = false };
        _viewport.Child = new Grid { Children = { dots, canvas } };
        _viewport.Classes.Add("agent-canvas");
        _viewport[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyCardBrush");
        _viewport[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        _viewport.BorderThickness = new Thickness(1);
        _viewport.CornerRadius = new CornerRadius(10);
        AutomationProperties.SetName(_viewport, "Draggable agent graph");
        ActualThemeVariantChanged += (_, _) => dots.InvalidateVisual();
        Grid.SetRow(_viewport, 1);
        Children.Add(_viewport);

        _legend = new WrapPanel { Orientation = Orientation.Horizontal, Children = { Legend(false), Legend(true) } };
        Grid.SetRow(_legend, 2);
        Children.Add(_legend);
        _detailsScroll = new ScrollViewer { Content = _details, VerticalContentAlignment = VerticalAlignment.Top };
        SizeChanged += (_, _) => _detailsScroll.Height = Math.Clamp(Bounds.Height - 340, 90, 214);
        Grid.SetRow(_detailsScroll, 3);
        Children.Add(_detailsScroll);
        _empty.Content = DotUi.Card(new StackPanel { Spacing = 9, Children = { DotUi.Label("NoGraphTitle", "dot-section"), DotUi.Body(DotUi.Text("NoGraph"), "muted small") } });
        Grid.SetRow(_empty, 1);
        Children.Add(_empty);

        _viewport.PointerPressed += BeginPan;
        _viewport.PointerMoved += MovePointer;
        _viewport.PointerReleased += EndPointer;
        _viewport.PointerCaptureLost += (_, args) =>
        {
            if (ReferenceEquals(_dragPointer, args.Pointer))
                ClearDrag();
        };
        _viewport.PointerWheelChanged += (_, args) =>
        {
            if (args.Delta.Y == 0)
                return;
            ZoomAt(args.Delta.Y > 0 ? 1.18 : 1 / 1.18, args.GetPosition(_viewport));
            args.Handled = true;
        };
        _viewport.SizeChanged += (_, _) => { if (_fit && Populated) Fit(); };
        minus.Click += (_, _) => CenterZoom(1 / 1.18);
        plus.Click += (_, _) => CenterZoom(1.18);
        fit.Click += (_, _) => Fit();
        reset.Click += (_, _) => { _layout.Reset(_tasks, _rootLabel != null); Reposition(); Fit(); };
    }

    internal void Show(IReadOnlyList<DotTaskReport> tasks, DotGraphLayout layout, DotReportStatus? reportStatus = null, string? rootLabel = null, string? rootState = null)
    {
        var sameConversation = ReferenceEquals(_layout, layout);
        if (_shown && sameConversation && _reportStatus == reportStatus && _rootLabel == rootLabel && _rootState == rootState && DotGraphReportPresentation.SameTasks(_tasks, tasks))
            return;
        _shown = true;
        var initialSelection = !sameConversation || _tasks.Count == 0;
        _layout = layout;
        _tasks = tasks;
        _reportStatus = reportStatus;
        _rootLabel = rootLabel;
        _rootState = rootState;
        _layout.Update(tasks, rootLabel != null);
        if (!sameConversation)
        {
            _selected = null;
            _fit = true;
            ClearDrag();
        }
        if (initialSelection || _selected is not null && !_tasks.Any(task => task.TaskId == _selected))
            _selected = tasks.FirstOrDefault()?.TaskId;
        if (_draggingNode && _dragNode is { } dragged && !_tasks.Any(task => task.TaskId == dragged))
            ClearDrag();
        Draw();
        if (_fit && Populated)
            Fit();
    }

    internal void MoveNode(string? id, Point position)
    {
        if (id is not null)
            _layout.Move(id, position);
        else
            _layout.MoveRoot(position);
        RepositionNode(id);
    }

    private void Draw()
    {
        _nodes.Children.Clear();
        _edges.Children.Clear();
        _buttons.Clear();
        _incident.Clear();
        _rootEdges.Clear();
        _rootButton = null;
        _subtitle.Text = !Populated
            ? DotUi.Text("GraphEmptySubtitle")
            : DotUi.Text("GraphSnapshot");
        var populated = Populated;
        if (_legendRelay != (_rootLabel != null))
        {
            _legendRelay = _rootLabel != null;
            _legend.Children.Clear();
            _legend.Children.Add(Legend(false, _legendRelay));
            _legend.Children.Add(Legend(true));
        }
        _empty.IsVisible = !populated;
        _tools.IsVisible = _viewport.IsVisible = _legend.IsVisible = _detailsScroll.IsVisible = populated;
        if (!populated)
        {
            _details.Content = null;
            ClearDrag();
            return;
        }

        var rootState = _rootState != null ? DotGraphReportPresentation.TaskStatus(_rootState) : DotGraphReportPresentation.RootStatus(_reportStatus);
        var coordinator = new NodePresentation(null, _rootLabel ?? "OpenAI Dot", DotUi.Text(_rootLabel != null ? "RelayReportedRoot" : "GraphLead")) { State = rootState };
        _rootButton = CreateNode(coordinator);
        _nodes.Children.Add(_rootButton);
        for (var index = 0; index < _tasks.Count; index++)
        {
            var task = _tasks[index];
            var state = DotGraphReportPresentation.TaskStatus(task.State);
            var presentation = new NodePresentation(task.TaskId, task.Title, task.Agent) { State = state };
            var button = CreateNode(presentation);
            _buttons.Add(task.TaskId, button);
            _nodes.Children.Add(button);
            _incident.Add(task.TaskId, []);
        }
        for (var index = 0; index < _tasks.Count; index++)
        {
            var task = _tasks[index];
            var working = DotGraphReportPresentation.IsWorking(task.State);
            var hasDependency = false;
            for (var dependency = 0; dependency < task.DependsOn.Count; dependency++)
            {
                var source = task.DependsOn[dependency];
                if (!_incident.ContainsKey(source))
                    continue;
                AddEdge(source, task.TaskId, working);
                hasDependency = true;
            }
            if (!hasDependency)
                AddEdge(null, task.TaskId, working);
        }
        Reposition();
        UpdateSelection();
        UpdateDetails();
    }

    private Button CreateNode(NodePresentation presentation)
    {
        var title = DotUi.Body(presentation.Title, "strong");
        title.FontSize = 12;
        title.FontWeight = FontWeight.SemiBold;
        title.MaxLines = 1;
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        Control icon = presentation.Id is null ? DotUi.Mark(14) : new LineIcon { Data = IconGeometry.Bot, Width = 14, Height = 14 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Children = { icon, title } };
        Grid.SetColumn(title, 1);
        var agent = DotUi.Body(presentation.Agent, "dot-meta");
        agent.MaxLines = 1;
        agent.TextWrapping = TextWrapping.NoWrap;
        agent.TextTrimming = TextTrimming.CharacterEllipsis;
        var chip = DotUi.Tag(presentation.State.Label, presentation.State.Tone);
        var content = new StackPanel { Spacing = 4, Children = { header, agent, chip } };
        var button = new Button { Content = content, Width = DotGraphLayout.NodeWidth, Height = DotGraphLayout.NodeHeight,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 6), ClipToBounds = true };
        button.Classes.Add("graph-node");
        AutomationProperties.SetName(button, presentation.Title);
        ToolTip.SetTip(button, presentation.Title);
        var id = presentation.Id;
        button.AddHandler(PointerPressedEvent, (_, args) => BeginNode(id, args), RoutingStrategies.Tunnel);
        button.Click += (_, _) => Select(id);
        return button;
    }

    private static Control Legend(bool working, bool parent = false)
    {
        var line = new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, 7), EndPoint = new Point(20, 7), Width = 22, Height = 14,
            StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
        var resource = working ? "ParleyWorkingBrush" : "ParleyLine2Brush";
        line[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = new DynamicResourceExtension(resource);
        if (working)
            line.StrokeDashArray = [4, 4];
        var text = working ? DotUi.Text("GraphWorkingLegend") : DotUi.Text(parent ? "RelayParentRelation" : "GraphDependencyLegend");
        var label = DotUi.Body(text, "dot-meta");
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 0, 16, 0), Children = { line, label } };
    }

    private void AddEdge(string? source, string target, bool working)
    {
        var edge = new DotGraphEdge(source, target, working);
        _edges.Children.Add(edge.Visual);
        if (source is null)
            _rootEdges.Add(edge);
        else
            _incident[source].Add(edge);
        _incident[target].Add(edge);
        edge.Update(_layout);
    }

    private void Reposition()
    {
        if (_rootButton is not null && _layout.RootPosition is { } root)
            Place(_rootButton, root);
        foreach (var (id, button) in _buttons)
        {
            if (_layout.TryGetPosition(id, out var point))
                Place(button, point);
        }
        for (var index = 0; index < _rootEdges.Count; index++)
            _rootEdges[index].Update(_layout);
        foreach (var (id, edges) in _incident)
        {
            for (var index = 0; index < edges.Count; index++)
                if (edges[index].Source == id)
                    edges[index].Update(_layout);
        }
    }

    private void RepositionNode(string? id)
    {
        if (!_layout.TryGetPosition(id, out var point))
            return;
        var button = id is null ? _rootButton : _buttons.GetValueOrDefault(id);
        if (button is not null)
            Place(button, point);
        var edges = id is null ? _rootEdges : _incident.GetValueOrDefault(id);
        if (edges is null)
            return;
        for (var index = 0; index < edges.Count; index++)
            edges[index].Update(_layout);
    }

    private static void Place(Button button, Point point)
    {
        Canvas.SetLeft(button, point.X);
        Canvas.SetTop(button, point.Y);
    }

    private void Select(string? id)
    {
        if (_selected == id)
            return;
        _selected = id;
        UpdateSelection();
        UpdateDetails();
    }

    private void UpdateSelection()
    {
        if (_rootButton is not null)
            SetSelected(_rootButton, _selected is null);
        foreach (var (key, button) in _buttons)
            SetSelected(button, _selected == key);
    }

    private static void SetSelected(Button button, bool selected)
    {
        button.Classes.Set("selected", selected);
        var brush = selected ? "ParleyTextBrush" : "ParleyLine2Brush";
        button[!Button.BorderBrushProperty] = new DynamicResourceExtension(brush);
        button.BorderThickness = new Thickness(selected ? 2 : 1);
    }

    private void UpdateDetails()
    {
        _detailsScroll.Offset = default;
        if (_selected is null)
        {
            var title = DotUi.Body(_rootLabel ?? "OpenAI Dot · Lead Agent", "dot-section");
            var detail = DotUi.Body(DotUi.Text(_rootLabel != null ? "RelayReportedRoot" : "GraphLeadDetail"), "muted small");
            var content = new StackPanel { Spacing = 5, Children = { title, detail } };
            _details.Content = DotUi.Card(content);
            return;
        }
        var task = _tasks.FirstOrDefault(task => task.TaskId == _selected);
        if (task is null)
            return;
        _details.Content = DotUi.TaskDetail(task, _tasks);
    }

    private void BeginPan(object? sender, PointerPressedEventArgs args)
    {
        if (_dragPointer is not null || !args.GetCurrentPoint(_viewport).Properties.IsLeftButtonPressed || _draggingNode)
            return;
        _start = args.GetPosition(_viewport);
        _startPan = new Vector(_pan.X, _pan.Y);
        _moved = false;
        _dragPointer = args.Pointer;
        _dragPointer.Capture(_viewport);
    }

    private void BeginNode(string? id, PointerPressedEventArgs args)
    {
        if (_dragPointer is not null || !args.GetCurrentPoint(_viewport).Properties.IsLeftButtonPressed || !_layout.TryGetPosition(id, out _startNode))
            return;
        Select(id);
        _dragNode = id;
        _draggingNode = true;
        _start = args.GetPosition(_viewport);
        _moved = false;
        _dragPointer = args.Pointer;
        _dragPointer.Capture(_viewport);
        args.Handled = true;
    }

    private void MovePointer(object? sender, PointerEventArgs args)
    {
        if (!ReferenceEquals(_dragPointer, args.Pointer) || _start is not { } start)
            return;
        var point = args.GetPosition(_viewport);
        var delta = new Vector(point.X - start.X, point.Y - start.Y);
        if (!_moved && delta.Length < 3)
            return;
        _moved = true;
        _fit = false;
        if (_draggingNode)
        {
            var position = _startNode + delta / _scale.ScaleX;
            MoveNode(_dragNode, position);
        }
        else
        {
            _pan.X = _startPan.X + delta.X;
            _pan.Y = _startPan.Y + delta.Y;
        }
    }

    private void EndPointer(object? sender, PointerReleasedEventArgs args)
    {
        if (!ReferenceEquals(_dragPointer, args.Pointer))
            return;
        ClearDrag();
        args.Handled = true;
    }

    private void ClearDrag()
    {
        var pointer = _dragPointer;
        _dragPointer = null;
        _start = null;
        _dragNode = null;
        _draggingNode = false;
        if (pointer?.Captured == _viewport)
            pointer.Capture(null);
    }

    private void CenterZoom(double factor) => ZoomAt(factor, new Point(_viewport.Bounds.Width / 2, _viewport.Bounds.Height / 2));

    private void ZoomAt(double factor, Point anchor)
    {
        var fitScale = _layout.FitView(_viewport.Bounds.Size).Scale;
        var next = DotGraphLayout.ZoomScale(_scale.ScaleX, factor, fitScale);
        var ratio = next / _scale.ScaleX;
        _pan.X = anchor.X - (anchor.X - _pan.X) * ratio;
        _pan.Y = anchor.Y - (anchor.Y - _pan.Y) * ratio;
        _scale.ScaleX = _scale.ScaleY = next;
        _zoom.Text = FormatScale(next);
        _fit = false;
    }

    private void Fit()
    {
        var view = _layout.FitView(_viewport.Bounds.Size);
        _scale.ScaleX = _scale.ScaleY = view.Scale;
        _pan.X = view.Pan.X;
        _pan.Y = view.Pan.Y;
        _zoom.Text = FormatScale(view.Scale);
        _fit = true;
    }

    private static string FormatScale(double scale) => scale < 0.01 ? $"{scale:P2}" : scale < 0.1 ? $"{scale:P1}" : $"{scale:P0}";

    private sealed record NodePresentation(string? Id, string Title, string Agent)
    {
        public (string Label, string Tone) State { get; init; }
    }

    private sealed class DotGrid : Control
    {
        public override void Render(DrawingContext context)
        {
            if (!this.TryFindResource("ParleyLine2Brush", ActualThemeVariant, out var resource) || resource is not IBrush dots)
                return;
            for (var x = 9d; x < Bounds.Width; x += 18)
                for (var y = 9d; y < Bounds.Height; y += 18)
                    context.DrawEllipse(dots, null, new Point(x, y), 1, 1);
        }
    }
}
