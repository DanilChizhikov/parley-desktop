using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal static class ShortcutReference
{
    internal static Control Create()
    {
        var mac = OperatingSystem.IsMacOS();
        var mod = mac ? "⌘" : "Ctrl+";
        var shift = mac ? "⇧" : "Shift+";
        (string Resource, string[] Keys)[] shortcuts =
        [
            ("SearchChatsAndCommands", [mod + "K"]),
            ("FindProjectShortcut", [shift + mod + "K"]),
            ("NewChat", [mod + "N", mod + "T"]),
            ("CloseTab", [mod + "W"]),
            ("NextPreviousTab", [mod + "Tab", shift + mod + "Tab"]),
            ("ToggleSidebar", [mod + "B"]),
            ("ChatDetails", [mod + "I"]),
            ("SplitView", [mod + "\\"]),
            ("Preferences", [mod + ","]),
            ("Send", ["Enter", mod + "Enter"]),
            ("ComposerNewLine", [shift + "Enter"]),
            ("CyclePermissions", [shift + "Tab"]),
            ("Save", [mod + "S"]),
            ("ClosePanelOrDialog", ["Esc"]),
        ];
        var rows = new StackPanel();
        var framed = new Border { Child = rows };
        framed.Classes.Add("settings-list");
        for (var index = 0; index < shortcuts.Length; index++)
        {
            var item = shortcuts[index];
            var label = Typography.Text(UiText.Get(item.Resource), "label");
            label.VerticalAlignment = VerticalAlignment.Center;
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            for (var key = 0; key < item.Keys.Length; key++)
            {
                var cap = new Border { Child = Typography.Text(item.Keys[key], "path") };
                cap.Classes.Add("keycap");
                keys.Children.Add(cap);
            }
            Grid.SetColumn(keys, 1);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 38,
                Margin = new Thickness(12, 0), Children = { label, keys } };
            rows.Children.Add(row);
            if (index < shortcuts.Length - 1)
            {
                var divider = new Border();
                divider.Classes.Add("divider");
                rows.Children.Add(divider);
            }
        }
        return framed;
    }
}
