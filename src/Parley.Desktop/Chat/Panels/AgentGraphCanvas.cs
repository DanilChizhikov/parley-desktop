using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Panels;

internal sealed class AgentGraphCanvas : Border
{
    private const double NodeWidth = 204;
    private const double NodeHeight = 76;

    private readonly Canvas _canvas = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _pan = new();
    private Point? _dragStart;
    private Vector _panStart;
    private bool _moved;
    private Size _content;

    internal string? Selected { get; private set; }

    internal event Action<string>? NodeSelected;

    internal AgentGraphCanvas()
    {
        Classes.Add("agent-canvas");
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_pan);
        _canvas.RenderTransform = group;
        _canvas.RenderTransformOrigin = RelativePoint.TopLeft;
        var dots = new DotGrid();
        Child = new Grid { Children = { dots, _canvas } };
        ActualThemeVariantChanged += (_, _) => dots.InvalidateVisual();
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _dragStart = args.GetPosition(this);
                _panStart = new Vector(_pan.X, _pan.Y);
            }
        };
        PointerMoved += (_, args) =>
        {
            if (_dragStart is { } start)
            {
                var delta = args.GetPosition(this) - start;
                _pan.X = _panStart.X + delta.X;
                _pan.Y = _panStart.Y + delta.Y;
                _moved = true;
            }
        };
        PointerReleased += (_, _) => _dragStart = null;
        PointerWheelChanged += (_, args) =>
        {
            var factor = args.Delta.Y > 0 ? 1.1 : 1 / 1.1;
            var scale = Math.Clamp(_scale.ScaleX * factor, 0.4, 2.2);
            var point = args.GetPosition(this);
            var ratio = scale / _scale.ScaleX;
            _pan.X = point.X - (point.X - _pan.X) * ratio;
            _pan.Y = point.Y - (point.Y - _pan.Y) * ratio;
            _scale.ScaleX = scale;
            _scale.ScaleY = scale;
            _moved = true;
            args.Handled = true;
        };
        SizeChanged += (_, _) => Fit();
        DoubleTapped += (_, _) =>
        {
            _moved = false;
            Fit();
        };
    }

    internal void Show(IReadOnlyList<AgentNode> nodes, string? selected, Func<AgentNode, bool>? filter = null)
    {
        Selected = selected ?? Selected ?? nodes.FirstOrDefault()?.Id;
        _canvas.Children.Clear();
        var positions = AgentGraphLayout.Layout(nodes);
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            if (node.ParentId is not { } parent || !positions.TryGetValue(parent, out var from) || !positions.TryGetValue(node.Id, out var to))
            {
                continue;
            }

            var edge = Edge((from.X + NodeWidth, from.Y + NodeHeight / 2),
                (to.X, to.Y + NodeHeight / 2), node.Status == ToolRunStatus.Running);
            _canvas.Children.Add(edge);
        }

        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            if (!positions.TryGetValue(node.Id, out var position))
            {
                continue;
            }

            var card = Node(node);
            card.Opacity = filter?.Invoke(node) == false ? 0.35 : 1;
            Canvas.SetLeft(card, position.X);
            Canvas.SetTop(card, position.Y);
            _canvas.Children.Add(card);
        }

        var width = positions.Values.Select(point => point.X).DefaultIfEmpty().Max() + NodeWidth;
        var height = positions.Values.Select(point => point.Y).DefaultIfEmpty().Max() + NodeHeight;
        _content = new Size(width, height);
        Fit();
    }

    private void Fit()
    {
        if (_moved || Bounds.Width <= 0 || _content.Width <= 0)
        {
            return;
        }

        const double margin = 16;
        var scale = Math.Clamp(Math.Min((Bounds.Width - margin * 2) / _content.Width, (Bounds.Height - margin * 2) / _content.Height), 0.4, 1);
        _scale.ScaleX = scale;
        _scale.ScaleY = scale;
        _pan.X = Math.Max(margin, (Bounds.Width - _content.Width * scale) / 2);
        _pan.Y = Math.Max(margin, (Bounds.Height - _content.Height * scale) / 2);
    }

    private static Path Edge((double X, double Y) from, (double X, double Y) to, bool running)
    {
        var middle = (from.X + to.X) / 2;
        var figure = new PathFigure { StartPoint = new Point(from.X, from.Y), IsClosed = false, IsFilled = false };
        var curve = new BezierSegment { Point1 = new Point(middle, from.Y), Point2 = new Point(middle, to.Y), Point3 = new Point(to.X, to.Y) };
        figure.Segments!.Add(curve);
        var geometry = new PathGeometry();
        geometry.Figures!.Add(figure);
        var path = new Path { Data = geometry, StrokeThickness = 1.5 };
        var brush = running ? "ParleyWorkingBrush" : "ParleyLine2Brush";
        path[!Shape.StrokeProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(brush);
        if (running)
        {
            path.StrokeDashArray = [4, 4];
            path.Classes.Add("agent-live-edge");
        }
        return path;
    }

    private Border Node(AgentNode node)
    {
        Control status = node.Status == ToolRunStatus.Running
            ? new LoadingSpinner { Width = 12, Height = 12 }
            : node.Provider != Workspace.BackendKind.None ? new ProviderBadge(node.Provider, small: true) : new LineIcon
            {
                Data = node.Status switch
                {
                    ToolRunStatus.Failed => IconGeometry.CircleX,
                    ToolRunStatus.Stopped => IconGeometry.CircleStop,
                    _ => IconGeometry.CircleCheck,
                },
                Width = 13, Height = 13
            };
        status.Classes.Add(node.Status switch { ToolRunStatus.Failed => "danger", ToolRunStatus.Done => "success", ToolRunStatus.Running => "status-running", _ => "muted" });
        status.VerticalAlignment = VerticalAlignment.Center;
        var title = new TextBlock { Text = node.Title, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Children = { status, title } };
        Grid.SetColumn(title, 1);
        var detail = node.LastTool is null
            ? UiText.Format("AgentToolCalls", node.ToolCalls)
            : $"{UiText.Format("AgentToolCalls", node.ToolCalls)} · {node.LastTool}";
        var meta = Typography.Text(detail, "caption");
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        var label = UiText.Get(node.StatusKey);
        var tag = Typography.Text(label, node.Status == ToolRunStatus.Running ? "caption question" : "caption");
        var card = new Border { Child = new StackPanel { Spacing = 4, Children = { header, meta, tag } }, Width = NodeWidth, Height = NodeHeight };
        card.Classes.Add("agent-node");
        card.Classes.Set("selected", node.Id == Selected);
        card.Classes.Set("failed", node.Status == ToolRunStatus.Failed);
        ToolTip.SetTip(card, node.Title);
        card.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            Selected = node.Id;
            NodeSelected?.Invoke(node.Id);
        };
        return card;
    }

    private sealed class DotGrid : Control
    {
        public override void Render(DrawingContext context)
        {
            if (!this.TryFindResource("ParleyLine2Brush", ActualThemeVariant, out var resource) || resource is not IBrush dots)
            {
                return;
            }
            for (var x = 9d; x < Bounds.Width; x += 18)
            {
                for (var y = 9d; y < Bounds.Height; y += 18)
                {
                    context.DrawEllipse(dots, null, new Point(x, y), 0.75, 0.75);
                }
            }
        }
    }
}
