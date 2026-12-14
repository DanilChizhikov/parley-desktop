using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Properties;
using Parley.Desktop.Appearance;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Infrastructure;

internal static class ChoiceDialog
{
    internal static Task<int> ShowAsync(Window owner, (string Title, string Body) text, params string[] options)
    {
        var body = Body(text.Body);
        return ShowAsync(owner, (text.Title, (Control)body), options);
    }

    internal static Task<int> ShowAsync(Window owner, (string Title, Control Body) text, params string[] options) =>
        ShowAsync(owner, text, (options, false));

    internal static Task<int> ShowDangerAsync(Window owner, (string Title, string Body) text, params string[] options)
    {
        var body = Body(text.Body);
        return ShowAsync(owner, (text.Title, (Control)body), (options, true));
    }

    private static TextBlock Body(string text)
    {
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        body.Classes.Add("muted");
        return body;
    }

    private static async Task<int> ShowAsync(Window owner, (string Title, Control Body) text, (string[] Options, bool Danger) choices)
    {
        var options = choices.Options;
        var dialog = new DialogView<int?> { Title = text.Title };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var bypass = text.Title == UiText.Get("ModeBypassPermissions");
        var icon = bypass ? IconGeometry.ShieldAlert : choices.Danger ? IconGeometry.Trash : IconGeometry.CircleHelp;
        var tone = bypass ? "working" : choices.Danger ? "danger" : "muted";
        dialog.SetLayout(text.Body, buttons, (icon, null, tone));
        var cancel = UiText.Get("CancelAction");
        var hasCancel = options.Length > 1 && options[^1] == cancel;
        for (var index = 0; index < options.Length; index++)
        {
            var choice = index;
            var button = new Button { Content = options[index], IsDefault = index == 0 && !choices.Danger && !bypass };
            if (index == 0)
            {
                button.Classes.Add(choices.Danger ? "destructive" : "primary");
            }

            button.Classes.Set("quiet", hasCancel && index == options.Length - 1);
            button.Click += (_, _) => dialog.Close((int?)choice);
            buttons.Children.Insert(0, button);
        }

        return await dialog.ShowDialog(owner) ?? -1;
    }
}
