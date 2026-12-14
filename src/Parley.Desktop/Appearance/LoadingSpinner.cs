using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Parley.Desktop.Appearance;

public sealed class LoadingSpinner : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<LoadingSpinner, IBrush?>(nameof(Foreground));

    private static readonly TimeSpan Revolution = TimeSpan.FromMilliseconds(900);

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    private DispatcherTimer? _timer;
    private DateTime _started;

    static LoadingSpinner()
    {
        AffectsRender<LoadingSpinner>(ForegroundProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        var thickness = Math.Max(1.5, size / 8);
        var radius = size / 2 - thickness / 2;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var track = new Pen(Foreground, thickness, lineCap: PenLineCap.Round);
        var trackBrush = Foreground is ISolidColorBrush solid
            ? new SolidColorBrush(solid.Color, 0.2)
            : null;
        var trackPen = new Pen(trackBrush, thickness);
        context.DrawEllipse(null, trackPen, center, radius, radius);
        var elapsed = Motion.Reduced ? 0 : (DateTime.UtcNow - _started).TotalMilliseconds;
        var angle = elapsed / Revolution.TotalMilliseconds * Math.PI * 2;
        var sweep = Math.PI * 0.6;
        var start = new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
        var end = new Point(center.X + radius * Math.Cos(angle + sweep), center.Y + radius * Math.Sin(angle + sweep));
        var arc = new StreamGeometry();
        using (var drawing = arc.Open())
        {
            drawing.BeginFigure(start, isFilled: false);
            var arcSize = new Size(radius, radius);
            drawing.ArcTo(end, arcSize, 0, isLargeArc: false, SweepDirection.Clockwise);
            drawing.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, track, arc);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        if (Motion.Reduced)
        {
            return;
        }

        _started = DateTime.UtcNow;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnTick);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnDetachedFromVisualTree(args);
        _timer?.Stop();
        _timer = null;
    }

    private void OnTick(object? sender, EventArgs args)
    {
        if (IsEffectivelyVisible)
        {
            InvalidateVisual();
        }
    }
}
