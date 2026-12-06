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

    static UsageLimitRing()
    {
        AffectsRender<UsageLimitRing>(SessionFractionProperty, WeeklyFractionProperty, BackgroundProperty, ForegroundProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Min(center.X, center.Y) - 1.5;
        if (radius <= 0)
        {
            return;
        }

        var track = new Pen(Background, 1.5);
        context.DrawEllipse(null, track, center, radius, radius);
        var fill = new Pen(Foreground, 2, lineCap: PenLineCap.Round);
        DrawHalf(context, fill, (center, radius, SessionFraction, SweepDirection.Clockwise));
        DrawHalf(context, fill, (center, radius, WeeklyFraction, SweepDirection.CounterClockwise));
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
