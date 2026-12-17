using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal static class SettingsLayout
{
    internal static TextBlock Text(string text, string classes)
    {
        var label = Typography.Text(text, classes);
        label.TextWrapping = TextWrapping.Wrap;
        return label;
    }

    internal static StackPanel Section(string title, params Control[] children)
    {
        var section = new StackPanel { Spacing = 8 };
        var heading = Text(UiText.Get(title), "heading");
        section.Children.Add(heading);
        section.Children.AddRange(children);
        return section;
    }

    internal static Grid Header(Control title, Control actions)
    {
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 8, Children = { title, actions }
        };
        title.VerticalAlignment = VerticalAlignment.Center;
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1);
        header.SizeChanged += (_, args) =>
        {
            var stacked = args.NewSize.Width < 520;
            header.RowSpacing = stacked ? 6 : 0;
            header.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : GridLength.Auto;
            Grid.SetColumn(actions, stacked ? 0 : 1);
            Grid.SetRow(actions, stacked ? 1 : 0);
        };
        return header;
    }

    internal static Border List(params Control[] rows)
    {
        var items = new StackPanel();
        for (var index = 0; index < rows.Length; index++)
        {
            if (index > 0)
            {
                items.Children.Add(Divider());
            }

            items.Children.Add(rows[index]);
        }

        return new Border { Child = items, Classes = { "settings-list" } };
    }

    internal static Border Divider() => new() { Classes = { "divider" } };

    internal static Grid Row(Control label, Control input)
    {
        label.VerticalAlignment = VerticalAlignment.Center;
        input.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(input, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { label, input }, Classes = { "settings-row" }
        };
    }

    internal static Button Action(string resource, Geometry icon)
    {
        var label = UiText.Get(resource);
        var glyph = new LineIcon { Data = icon, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        var text = Text(label, string.Empty);
        text.VerticalAlignment = VerticalAlignment.Center;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { glyph, text } };
        var button = new Button { Content = content, Classes = { "small" } };
        AutomationProperties.SetName(button, label);
        return button;
    }
}
