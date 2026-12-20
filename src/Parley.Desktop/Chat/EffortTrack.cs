using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat;

internal sealed class EffortTrack(bool claude) : Control
{
    private readonly IBrush _fill = new SolidColorBrush(Color.Parse(claude ? "#D97757" : "#60A5FA"));
    private readonly IBrush _track = new SolidColorBrush(Color.FromArgb(56, 128, 128, 128));
    private readonly IBrush _dots = new SolidColorBrush(Color.FromArgb(112, 160, 160, 160));
    private readonly LinearGradientBrush _ultra = new()
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse(claude ? "#F5AC68" : "#8098ED"), 0),
            new GradientStop(Color.Parse(claude ? "#ED906A" : "#A295E7"), 0.5),
            new GradientStop(Color.Parse(claude ? "#EB795E" : "#B185ED"), 1)
        ]
    };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private int _value;
    private int _maximum;
    private bool _animate;
    private bool _attached;

    internal void Set(int value, int maximum, bool ultra)
    {
        _value = value;
        _maximum = Math.Max(0, maximum);
        _animate = ultra;
        _timer.IsEnabled = _attached && ultra && !Motion.Reduced;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        if (width < 26)
        {
            return;
        }

        var track = new Rect(0, 2, width, 24);
        var step = (width - 26) / Math.Max(1, _maximum);
        var thumb = 13 + step * _value;
        context.DrawRectangle(_track, null, track, 12, 12);
        if (_animate)
        {
            var time = Motion.Reduced ? 0 : Environment.TickCount64 / 1000.0;
            _ultra.GradientStops[1].Offset = 0.5 + 0.38 * Math.Sin(time * 1.8);
            context.DrawRectangle(_ultra, null, track, 12, 12);
            for (var i = 0; i < 19; i++)
            {
                var phase = time * (1.5 + i % 4 * 0.3) + i * 17;
                var point = new Point(12 + (width - 30) * (i * 37 % 89) / 90 + 5 * Math.Sin(phase), 14 + 6 * Math.Cos(phase));
                using var opacity = context.PushOpacity(0.56 + 0.38 * Math.Sin(phase * 1.7));
                var radius = 0.7 + (i % 5) * 0.18;
                context.DrawEllipse(Brushes.White, null, point, radius, radius);
            }
        }
        else
        {
            var fill = new Rect(0, 2, thumb + 10, 24);
            context.DrawRectangle(_fill, null, fill, 12, 12);
            for (var i = 0; i <= _maximum; i++)
            {
                var point = new Point(13 + step * i, 14);
                context.DrawEllipse(i < _value ? Brushes.White : _dots, null, point, 2, 2);
            }
        }

        var center = new Point(thumb, 14);
        context.DrawEllipse(Brushes.White, null, center, 13, 13);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        _attached = true;
        _timer.Tick += Animate;
        _timer.IsEnabled = _animate && !Motion.Reduced;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        _attached = false;
        _timer.Stop();
        _timer.Tick -= Animate;
        base.OnDetachedFromVisualTree(args);
    }

    private void Animate(object? sender, EventArgs args) => InvalidateVisual();
}
