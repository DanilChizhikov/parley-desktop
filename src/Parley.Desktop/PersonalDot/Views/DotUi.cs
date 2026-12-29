using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotUi
{
    internal static string Text(string key) => UiText.Get("Dot" + key);

    internal static TextBlock Label(string key, string classes = "") => Typography.Text(Text(key), classes);

    internal static TextBlock Body(string text, string classes = "body")
    {
        var label = Typography.Text(text, classes);
        label.TextWrapping = TextWrapping.Wrap;
        return label;
    }

    internal static Button Button(string key, string classes = "", Geometry? glyph = null)
    {
        var label = Text(key);
        var button = new Button { Content = label };
        button.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (glyph is not null)
        {
            var icon = new LineIcon { Data = glyph, Width = 14, Height = 14 };
            var text = Typography.Text(label, "");
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, text } };
            button.Content = content;
        }
        AutomationProperties.SetName(button, label);
        return button;
    }

    internal static Button Icon(string key, Geometry glyph)
    {
        var icon = new LineIcon { Data = glyph, Width = 14, Height = 14 };
        var button = new Button { Content = icon };
        button.Classes.AddRange(["quiet", "icon", "compact"]);
        LineIcon.Label(button, Text(key));
        return button;
    }

    internal static Control Mark(double size = 18)
    {
        var center = new Border { Width = size * .35, Height = size * .35, CornerRadius = new CornerRadius(size * .175), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        center[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyFrameBrush");
        var mark = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .25), Child = center, VerticalAlignment = VerticalAlignment.Center };
        mark[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyTextBrush");
        return mark;
    }

    internal static Border Card(Control content, string background = "ParleySurfaceBrush")
    {
        var border = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(12) };
        border[!Border.BackgroundProperty] = new DynamicResourceExtension(background);
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        return border;
    }

    internal static Grid Row(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { left, right } };
        Grid.SetColumn(right, 1);
        return grid;
    }
}
