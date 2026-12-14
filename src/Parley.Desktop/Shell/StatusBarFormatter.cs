using System.Globalization;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal static class StatusBarFormatter
{
    internal const double ContextWarningShare = 0.8;

    internal static string StatusText(ProjectStatus status, bool starting) => starting
        ? UiText.Get("StatusBarStarting")
        : status switch
        {
            ProjectStatus.Running => UiText.Get("StatusBarWorking"),
            ProjectStatus.NeedsInput => UiText.Get("StatusBarWaiting"),
            ProjectStatus.Stalled or ProjectStatus.RateLimited or ProjectStatus.Error => UiText.Get("StatusBarAttention"),
            _ => UiText.Get("StatusBarReady"),
        };

    internal static string Tokens(long value)
    {
        var culture = CultureInfo.InvariantCulture;
        return value switch
        {
            < 1_000 => value.ToString(culture),
            < 10_000 => (value / 1_000d).ToString("0.0", culture) + "k",
            < 1_000_000 => (value / 1_000d).ToString("0", culture) + "k",
            _ => (value / 1_000_000d).ToString("0.0", culture) + "M",
        };
    }

    internal static string TokenSummary(long input, long output)
    {
        var sent = Tokens(input);
        var received = Tokens(output);
        return $"↑{sent} ↓{received}";
    }

    internal static (string Text, bool Warning) Context(long used, long window)
    {
        if (window <= 0)
        {
            return (UiText.Get("StatusBarContextUnknown"), false);
        }

        var clamped = Math.Clamp(used, 0, window);
        var remaining = window - clamped;
        var percentage = (int)Math.Round(100d * remaining / window);
        var consumed = Tokens(clamped);
        var total = Tokens(window);
        var text = string.Format(CultureInfo.CurrentCulture, UiText.Get("StatusBarContext"), percentage, consumed, total);
        return (text, clamped >= window * ContextWarningShare);
    }
}
