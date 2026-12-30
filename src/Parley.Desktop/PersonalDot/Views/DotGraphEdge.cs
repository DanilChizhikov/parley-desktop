using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotGraphEdge
{
    private readonly PathFigure _figure = new() { IsClosed = false, IsFilled = false };
    private readonly BezierSegment _curve = new();

    internal string? Source { get; }
    internal string Target { get; }
    internal ShapePath Visual { get; }

    internal DotGraphEdge(string? source, string target, bool working)
    {
        Source = source;
        Target = target;
        _figure.Segments!.Add(_curve);
        var geometry = new PathGeometry();
        geometry.Figures!.Add(_figure);
        Visual = new ShapePath { Data = geometry, StrokeThickness = 1.5, IsHitTestVisible = false };
        var brush = working ? "ParleyWorkingBrush" : "ParleyLine2Brush";
        Visual[!Shape.StrokeProperty] = new DynamicResourceExtension(brush);
        if (working)
            Visual.StrokeDashArray = [5, 4];
    }

    internal void Update(DotGraphLayout layout)
    {
        if (!layout.TryGetPosition(Source, out var source) || !layout.TryGetPosition(Target, out var target))
            return;
        var deltaX = target.X - source.X;
        var deltaY = target.Y - source.Y;
        var fromLeft = deltaX < 0;
        if (Math.Abs(deltaX) < DotGraphLayout.NodeWidth / 2 && Math.Abs(deltaY) >= DotGraphLayout.NodeHeight)
        {
            var fromBottom = deltaY > 0;
            var start = source + new Vector(DotGraphLayout.NodeWidth / 2, fromBottom ? DotGraphLayout.NodeHeight : 0);
            var end = target + new Vector(DotGraphLayout.NodeWidth / 2, fromBottom ? 0 : DotGraphLayout.NodeHeight);
            var middle = (start.Y + end.Y) / 2;
            _figure.StartPoint = start;
            _curve.Point1 = new Point(start.X, middle);
            _curve.Point2 = new Point(end.X, middle);
            _curve.Point3 = end;
            return;
        }
        var from = source + new Vector(fromLeft ? 0 : DotGraphLayout.NodeWidth, DotGraphLayout.NodeHeight / 2);
        var to = target + new Vector(fromLeft ? DotGraphLayout.NodeWidth : 0, DotGraphLayout.NodeHeight / 2);
        var offset = Math.Clamp(Math.Abs(to.X - from.X) / 2, 16, 100) * (fromLeft ? -1 : 1);
        _figure.StartPoint = from;
        _curve.Point1 = new Point(from.X + offset, from.Y);
        _curve.Point2 = new Point(to.X - offset, to.Y);
        _curve.Point3 = to;
    }
}
