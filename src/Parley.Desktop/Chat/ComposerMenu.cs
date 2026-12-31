using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal static class ComposerMenu
{
    internal static void Bind(ComboBox picker, Func<MenuFlyout> build)
    {
        Route(picker, () =>
        {
            var menu = build();
            menu.ShowAt(picker);
        });
    }

    internal static void Route(ComboBox picker, Action open)
    {
        picker.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(picker).Properties.IsLeftButtonPressed)
                return;

            e.Handled = true;
            picker.Focus();
            open();
        }, RoutingStrategies.Tunnel);
        picker.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space or Key.F4 or Key.Down or Key.Up))
                return;

            e.Handled = true;
            open();
        }, RoutingStrategies.Tunnel);
        picker.DropDownOpened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!picker.IsDropDownOpen)
                return;

            picker.IsDropDownOpen = false;
            if (picker.IsEffectivelyVisible && picker.IsEffectivelyEnabled)
                open();
        });
    }

    internal static MenuFlyout Providers(ComboBox picker, Action configure)
    {
        var menu = Create("Provider");
        for (var index = 0; index < picker.Items.Count; index++)
        {
            if (picker.Items[index] is not BackendProfile profile)
                continue;

            var title = profile.DisplayName;
            var backend = UiText.Get("Backend" + profile.Kind);
            var model = profile.Model ?? UiText.Get("DefaultModel");
            var description = $"{backend} · {model}";
            var badge = new ProviderBadge(profile.Kind);
            var row = Entry(title, description, picker.SelectedIndex == index);
            row.Icon = badge;
            row.Click += (_, _) =>
            {
                if (picker.Items.Contains(profile))
                    picker.SelectedItem = profile;
            };
            menu.Items.Add(row);
        }

        var divider = new Separator();
        menu.Items.Add(divider);
        var settings = new LineIcon { Data = IconGeometry.Settings, Width = 14, Height = 14 };
        var caption = UiText.Get("ConfigureProvider");
        var action = new MenuItem { Header = caption, Icon = settings };
        action.Click += (_, _) => configure();
        menu.Items.Add(action);
        return menu;
    }

    internal static MenuFlyout Modes(ComboBox picker, Action<PermissionMode> choose,
        (PlanningStyle Current, Action<PlanningStyle> Select)? planning = null)
    {
        var menu = Create("Permissions");
        var modes = picker.Items;
        for (var index = 0; index < modes.Count; index++)
        {
            if (modes[index] is not PermissionMode mode || mode is PermissionMode.Plan or PermissionMode.BypassPermissions)
                continue;

            var option = Mode(picker, mode, choose);
            menu.Items.Add(option);
        }

        var bypass = Mode(picker, PermissionMode.BypassPermissions, choose);
        menu.Items.Add(bypass);
        if (modes.Contains(PermissionMode.Plan))
        {
            var group = new Separator();
            menu.Items.Add(group);
            var heading = Heading("PlanningGroup");
            menu.Items.Add(heading);
            if (planning is { } selection)
            {
                for (var i = 0; i < PlanningModes.Styles.Length; i++)
                {
                    var style = PlanningModes.Styles[i];
                    var key = PlanningModes.Key(style);
                    var title = UiText.Get("Mode" + key);
                    var description = UiText.Get("ModeHint" + key);
                    var selected = picker.SelectedItem is PermissionMode.Plan && selection.Current == style;
                    var row = Entry(title, description, selected);
                    row.Icon = new LineIcon { Data = PlanningModes.Icon(style), Width = 14, Height = 14 };
                    row.Click += (_, _) =>
                    {
                        if (picker.Items.Contains(PermissionMode.Plan))
                            selection.Select(style);
                    };
                    menu.Items.Add(row);
                }
            }
            else
            {
                var plan = Mode(picker, PermissionMode.Plan, choose);
                menu.Items.Add(plan);
            }
        }

        var divider = new Separator();
        menu.Items.Add(divider);
        var shortcut = UiText.Get("CyclePermissions");
        var hint = Typography.Text($"⇧ Tab  {shortcut}", "small muted");
        var footer = new MenuItem { Header = hint, IsEnabled = false };
        menu.Items.Add(footer);
        return menu;
    }

    private static MenuFlyout Create(string title)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedLeft };
        var heading = Heading(title);
        menu.Items.Add(heading);
        return menu;
    }

    private static MenuItem Heading(string key)
    {
        var caption = UiText.Get(key).ToUpperInvariant();
        var text = Typography.Text(caption, "caption muted");
        text.FontWeight = FontWeight.SemiBold;
        return new MenuItem { Header = text, IsEnabled = false, Opacity = 1, MinHeight = 24 };
    }

    private static MenuItem Mode(ComboBox picker, PermissionMode mode, Action<PermissionMode> choose)
    {
        var available = picker.Items.Contains(mode);
        var title = UiText.Get("Mode" + mode);
        var description = UiText.Get(available ? "ModeHint" + mode : "BypassRequiresWorktree");
        var geometry = ChatPaneView.ModeIcon(mode);
        var icon = new LineIcon { Data = geometry, Width = 14, Height = 14 };
        var row = Entry(title, description, Equals(picker.SelectedItem, mode));
        row.Icon = icon;
        row.IsEnabled = available;
        if (mode == PermissionMode.BypassPermissions)
            row.Classes.Add("danger");
        row.Click += (_, _) =>
        {
            if (picker.Items.Contains(mode))
                choose(mode);
        };
        return row;
    }

    private static MenuItem Entry(string title, string description, bool selected)
    {
        var name = Typography.Text(title, "label");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var hint = Typography.Text(description, "caption muted");
        hint.TextWrapping = TextWrapping.Wrap;
        var content = new StackPanel { Spacing = 2, Children = { name, hint } };
        var check = new LineIcon { Data = IconGeometry.Check, Width = 14, Height = 14, IsVisible = selected,
            VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(check, 1);
        var header = new Grid { Width = 218, ColumnDefinitions = new ColumnDefinitions("*,14"), ColumnSpacing = 6,
            Children = { content, check } };
        var item = new MenuItem { Header = header };
        AutomationProperties.SetName(item, title);
        AutomationProperties.SetHelpText(item, description);
        return item;
    }
}
