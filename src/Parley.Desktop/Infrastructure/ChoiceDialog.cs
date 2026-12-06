using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Properties;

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

    internal static Window Create(string title, double width)
    {
        var dialog = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.Classes.Add("dialog");
        return dialog;
    }

    internal static TextBlock Heading(string title)
    {
        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.Classes.Add("heading");
        return heading;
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
        var dialog = Create(text.Title, 460);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var heading = Heading(text.Title);
        dialog.Content = new StackPanel { Spacing = 10, Margin = new Thickness(20), Children = { heading, text.Body, buttons } };
        var cancel = UiText.Get("CancelAction");
        var hasCancel = options.Length > 1 && options[^1] == cancel;
        for (var index = 0; index < options.Length; index++)
        {
            var choice = index;
            var button = new Button { Content = options[index], IsCancel = index == options.Length - 1, IsDefault = index == 0 };
            if (index == 0)
            {
                button.Classes.Add(choices.Danger ? "destructive" : "primary");
            }

            button.Classes.Set("quiet", hasCancel && index == options.Length - 1);
            button.Click += (_, _) => dialog.Close((int?)choice);
            buttons.Children.Insert(0, button);
        }

        return await dialog.ShowDialog<int?>(owner) ?? -1;
    }
}
