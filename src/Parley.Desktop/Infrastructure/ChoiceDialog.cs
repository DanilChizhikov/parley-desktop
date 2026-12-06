using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Infrastructure;

internal static class ChoiceDialog
{
    internal static Task<int> ShowAsync(Window owner, (string Title, string Body) text, params string[] options)
    {
        var body = new TextBlock { Text = text.Body, TextWrapping = TextWrapping.Wrap };
        return ShowAsync(owner, (text.Title, (Control)body), options);
    }

    internal static async Task<int> ShowAsync(Window owner, (string Title, Control Body) text, params string[] options)
    {
        var dialog = new Window
        {
            Title = text.Title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.Classes.Add("dialog");
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8 };
        var divider = new Border();
        divider.Classes.Add("divider");
        dialog.Content = new StackPanel { Spacing = 14, Margin = new Avalonia.Thickness(22), Children = { text.Body, divider, buttons } };
        var cancel = UiText.Get("CancelAction");
        for (var i = 0; i < options.Length; i++)
        {
            var choice = i;
            var button = new Button { Content = options[i], IsCancel = i == options.Length - 1 };
            button.Classes.Set("quiet", options[i] == cancel);
            button.Click += (_, _) => dialog.Close((int?)choice);
            buttons.Children.Add(button);
        }

        return await dialog.ShowDialog<int?>(owner) ?? -1;
    }
}
