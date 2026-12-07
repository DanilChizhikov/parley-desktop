using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Panels;

internal static class LimitsPopupView
{
    internal static Control Create(PlanLimitsReported? limits, (DateTimeOffset? Updated, bool Loading) state, Action openUsage)
    {
        var now = DateTimeOffset.Now;
        var title = Typography.Text(UiText.Get("PlanLimits"), "heading");
        var panel = new StackPanel { Spacing = 12, Width = 300, Children = { title } };
        if (limits is null || limits.Unavailable)
        {
            var message = limits?.Unavailable == true ? "PlanLimitsUnavailable" : state.Loading ? "PlanLimitsLoading" : "PlanLimitsMissing";
            var text = Typography.Text(UiText.Get(message), "muted small");
            text.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(text);
            return panel;
        }

        var session = limits.Session is { } current ? LimitsFormat.Remaining(current.UsedPercent, current.ResetsAt, now) : 0;
        var weekly = limits.Weekly is { } week ? LimitsFormat.Remaining(week.UsedPercent, week.ResetsAt, now) : 0;
        var ring = new UsageLimitRing { Width = 72, Height = 72, SessionFraction = session / 100, WeeklyFraction = weekly / 100 };
        var rows = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        rows.Children.Add(Row("SessionLimit", limits.Session, ("ParleyRingSessionBrush", now)));
        rows.Children.Add(Row("WeeklyLimit", limits.Weekly, ("ParleyRingWeeklyBrush", now)));
        Grid.SetColumn(rows, 1);
        panel.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, Children = { ring, rows } });
        var footer = state.Updated is { } updated
            ? UiText.Format("PlanLimitsUpdated", updated.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture))
            : UiText.Get("PlanLimitsLoading");
        var usage = new Button { Content = UiText.Get("OpenUsage") };
        usage.Classes.Add("link");
        usage.Click += (_, _) => openUsage();
        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { Typography.Text(footer, "caption"), usage } };
        Grid.SetColumn(usage, 1);
        panel.Children.Add(bottom);
        return panel;
    }

    private static Control Row(string resource, PlanLimitWindow? window, (string Brush, DateTimeOffset Now) style)
    {
        var swatch = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        swatch[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(style.Brush);
        var name = Typography.Text(UiText.Get(resource), "small strong");
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { swatch, name } };
        if (window is null)
        {
            return new StackPanel { Spacing = 2, Children = { heading, Typography.Text(UiText.Get("PlanLimitsNoData"), "caption") } };
        }

        var left = LimitsFormat.Remaining(window.UsedPercent, window.ResetsAt, style.Now);
        var percent = Typography.Text(UiText.Format("LimitLeft", Math.Round(left)), "small");
        var reset = Typography.Text(LimitsFormat.Reset(window.ResetsAt, style.Now), "caption");
        return new StackPanel { Spacing = 2, Children = { heading, percent, reset } };
    }
}
