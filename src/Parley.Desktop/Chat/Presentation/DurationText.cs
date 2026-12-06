using System.Globalization;

namespace Parley.Desktop.Chat.Presentation;

internal static class DurationText
{
    internal static string Seconds(TimeSpan duration)
    {
        var seconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
        if (seconds < 60)
        {
            return seconds.ToString(CultureInfo.InvariantCulture) + "s";
        }

        var minutes = seconds / 60;
        return minutes < 60
            ? $"{minutes}m {seconds % 60}s"
            : $"{minutes / 60}h {minutes % 60}m";
    }

    internal static string Until(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "0m";
        }

        var totalMinutes = (int)Math.Ceiling(remaining.TotalMinutes);
        if (totalMinutes < 60)
        {
            return totalMinutes.ToString(CultureInfo.InvariantCulture) + "m";
        }

        var hours = totalMinutes / 60;
        return hours < 24 ? $"{hours}h {totalMinutes % 60}m" : $"{hours / 24}d {hours % 24}h";
    }
}
