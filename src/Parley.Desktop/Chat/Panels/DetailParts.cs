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

    internal static Control Stat(string label, string value)
    {
        var title = Label(label, "caption");
        var number = new TextBlock { Text = value, FontWeight = FontWeight.SemiBold, FontSize = Typography.Title };
        var stack = new StackPanel { Spacing = 2, Children = { title, number } };
        var frame = new Border { Child = stack, Padding = new Thickness(10, 8) };
        frame.Classes.Add("stat");
        return frame;
    }

    internal static Control Meter(string label, (double Percent, string Detail) value)
    {
        var title = Label(label, "small strong");
        var detail = Label(value.Detail, "caption");
        var bar = new ProgressBar { Value = Math.Clamp(value.Percent, 0, 100), Maximum = 100 };
        return new StackPanel { Spacing = 4, Children = { title, bar, detail } };
    }
}
