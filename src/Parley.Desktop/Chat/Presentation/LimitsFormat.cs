using System.Globalization;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Presentation;

internal static class LimitsFormat
{
    internal static double Remaining(double usedPercent, DateTimeOffset? resetsAt, DateTimeOffset now)
    {
        if (resetsAt is { } reset && reset <= now)
        {
            return 100d;
        }

        return double.IsFinite(usedPercent) ? Math.Clamp(100d - usedPercent, 0d, 100d) : 0d;
    }

    internal static string Reset(DateTimeOffset? resetsAt, DateTimeOffset now)
    {
        if (resetsAt is not { } reset)
        {
            return UiText.Get("LimitResetUnknown");
        }

        if (reset <= now)
        {
            return UiText.Get("LimitResetPassed");
        }

        var local = reset.ToLocalTime();
        var clock = (reset - now).TotalHours < 24
            ? local.ToString("HH:mm", CultureInfo.CurrentCulture)
            : local.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
        var format = UiText.Get("LimitResetsIn");
        return string.Format(CultureInfo.CurrentCulture, format, DurationText.Until(reset - now), clock);
    }
}
