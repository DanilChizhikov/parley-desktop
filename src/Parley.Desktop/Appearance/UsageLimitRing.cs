using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Parley.Desktop.Appearance;

public sealed class UsageLimitRing : TemplatedControl
{
    public static readonly StyledProperty<double> SessionFractionProperty =
        AvaloniaProperty.Register<UsageLimitRing, double>(nameof(SessionFraction));

    public static readonly StyledProperty<double> WeeklyFractionProperty =
        AvaloniaProperty.Register<UsageLimitRing, double>(nameof(WeeklyFraction));

    public static readonly StyledProperty<IBrush?> WeeklyBrushProperty =
        AvaloniaProperty.Register<UsageLimitRing, IBrush?>(nameof(WeeklyBrush));

    public double SessionFraction
    {
        get => GetValue(SessionFractionProperty);
        set => SetValue(SessionFractionProperty, value);
    }

    public double WeeklyFraction
    {
        get => GetValue(WeeklyFractionProperty);
        set => SetValue(WeeklyFractionProperty, value);
    }

    public IBrush? WeeklyBrush
    {
        get => GetValue(WeeklyBrushProperty);
        set => SetValue(WeeklyBrushProperty, value);
    }

    static UsageLimitRing()
    {
        AffectsRender<UsageLimitRing>(SessionFractionProperty, WeeklyFractionProperty, BackgroundProperty, ForegroundProperty, WeeklyBrushProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var thickness = Math.Max(2, Math.Min(Bounds.Width, Bounds.Height) / 8);
        var radius = Math.Min(center.X, center.Y) - thickness / 2;
        if (radius <= 0)
        {
            return;
        }

        var track = new Pen(Background, thickness);
        context.DrawEllipse(null, track, center, radius, radius);
        var session = new Pen(Foreground, thickness, lineCap: PenLineCap.Round);
        var weekly = new Pen(WeeklyBrush ?? Foreground, thickness, lineCap: PenLineCap.Round);
        DrawHalf(context, session, (center, radius, SessionFraction, SweepDirection.Clockwise));
        DrawHalf(context, weekly, (center, radius, WeeklyFraction, SweepDirection.CounterClockwise));
    }

    private static void DrawHalf(DrawingContext context, Pen pen,
        (Point Center, double Radius, double Fraction, SweepDirection Direction) half)
    {
        if (half.Fraction <= 0)
        {
            return;
        }

        var (center, radius, fraction, direction) = half;
        var sweep = fraction * Math.PI;
        var sign = direction == SweepDirection.Clockwise ? -1 : 1;
        var start = new Point(center.X, center.Y + radius);
        var end = new Point(center.X + sign * radius * Math.Sin(sweep), center.Y + radius * Math.Cos(sweep));
        var size = new Size(radius, radius);
        var arc = new StreamGeometry();
        using (var drawing = arc.Open())
        {
            drawing.BeginFigure(start, isFilled: false);
            drawing.ArcTo(end, size, 0, isLargeArc: false, direction);
            drawing.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, arc);
    }
}
