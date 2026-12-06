using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Parley.Desktop.Appearance;

internal sealed class SmoothBrushTransition : InterpolatingTransitionBase<IBrush?>
{
    protected override IBrush? Interpolate(double progress, IBrush? from, IBrush? to)
    {
        if (!TryReadColor(from, to, out var start) || !TryReadColor(to, from, out var end))
        {
            return progress < 0.5 ? from : to;
        }

        var alpha = Lerp(start.A, end.A, progress);
        if (alpha <= 0)
        {
            return to;
        }

        var red = LerpPremultiplied(start.R, end.R, (start.A, end.A), progress) / alpha;
        var green = LerpPremultiplied(start.G, end.G, (start.A, end.A), progress) / alpha;
        var blue = LerpPremultiplied(start.B, end.B, (start.A, end.A), progress) / alpha;
        var color = Color.FromArgb(ToByte(alpha), ToByte(red), ToByte(green), ToByte(blue));
        return new ImmutableSolidColorBrush(color);
    }

    private static bool TryReadColor(IBrush? brush, IBrush? counterpart, out Color color)
    {
        if (brush is ISolidColorBrush solid)
        {
            var source = solid.Color;
            var alpha = source.A * solid.Opacity;
            color = Color.FromArgb(ToByte(alpha), source.R, source.G, source.B);
            return true;
        }

        if (brush is null && counterpart is ISolidColorBrush other)
        {
            var source = other.Color;
            color = Color.FromArgb(0, source.R, source.G, source.B);
            return true;
        }

        color = default;
        return false;
    }

    private static double Lerp(double from, double to, double progress) => from + (to - from) * progress;

    private static double LerpPremultiplied(byte from, byte to, (byte From, byte To) alpha, double progress)
    {
        var start = from * (double)alpha.From;
        var end = to * (double)alpha.To;
        return Lerp(start, end, progress);
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
