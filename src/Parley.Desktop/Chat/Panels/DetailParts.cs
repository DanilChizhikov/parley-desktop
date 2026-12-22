using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat.Panels;

internal static class DetailParts
{
    internal static TextBlock Label(string? text, string classes = "")
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        var names = classes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        label.Classes.AddRange(names);
        return label;
    }

    internal static Control Empty(Geometry icon, string text)
    {
        var glyph = new LineIcon { Data = icon, Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center };
        glyph.Classes.Add("muted");
        var frame = new Border { Child = glyph, Width = 36, Height = 36, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center };
        frame.Classes.Add("empty-icon");
        var label = Label(text, "muted small");
        label.TextAlignment = TextAlignment.Center;
        return new StackPanel { Spacing = 10, Margin = new Thickness(8, 24, 8, 8), Children = { frame, label } };
    }

    internal static Control Callout(string text, string tone)
    {
        var label = Label(text, "small");
        var frame = new Border { Child = label, Padding = new Thickness(10, 8) };
        frame.Classes.Add("callout");
        frame.Classes.Add(tone);
        return frame;
    }

    internal static Control Section(string title, Control? trailing = null)
    {
        var heading = Label(title, "section-label");
        heading.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 0), MinHeight = 24, Children = { heading } };
        if (trailing is not null)
        {
            Grid.SetColumn(trailing, 1);
            grid.Children.Add(trailing);
        }

        return grid;
    }

    internal static ToggleSwitch Switch(bool on, bool enabled)
    {
        var toggle = new ToggleSwitch { IsChecked = on, IsEnabled = enabled, OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Top };
        toggle.Classes.Add("compact");
        return toggle;
    }

    internal static Control Row(Control leading, Control content, Control? trailing = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(content, 1);
        grid.Children.Add(leading);
        grid.Children.Add(content);
        if (trailing is not null)
        {
            Grid.SetColumn(trailing, 2);
            grid.Children.Add(trailing);
        }

        var row = new Border { Child = grid, Padding = new Thickness(10, 8, 6, 8) };
        row.Classes.Add("detail-row");
        return row;
    }

    internal static Control Stat(string label, string value, bool inline = false)
    {
        var title = Label(label, "faint");
        title.FontSize = inline ? 12 : 11;
        title.VerticalAlignment = VerticalAlignment.Center;
        var number = new TextBlock { Text = value, FontWeight = FontWeight.SemiBold, FontSize = 15 };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(inline ? "*,Auto" : "*"),
            RowDefinitions = new RowDefinitions(inline ? "Auto" : "Auto,Auto"),
            RowSpacing = 1, Children = { title, number }
        };
        Grid.SetRow(number, inline ? 0 : 1);
        Grid.SetColumn(number, inline ? 1 : 0);
        var frame = new Border { Child = grid, Padding = new Thickness(10, 8) };
        frame.Classes.Add("stat");
        return frame;
    }

    internal static Control Meter(string label, (double Percent, string Detail) value, string brush)
    {
        var title = Label(label, "small");
        title.VerticalAlignment = VerticalAlignment.Center;
        var detail = Label(value.Detail, "small muted");
        detail.TextAlignment = TextAlignment.Right;
        if (brush == "ParleyWorkingBrush")
        {
            detail[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyWorkingTextBrush");
        }
        Grid.SetColumn(detail, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Children = { title, detail } };
        var bar = new ProgressBar { Value = Math.Clamp(value.Percent, 0, 100), Maximum = 100 };
        bar[!ProgressBar.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(brush);
        Avalonia.Automation.AutomationProperties.SetName(bar, label);
        return new StackPanel { Spacing = 5, Children = { row, bar } };
    }
}
