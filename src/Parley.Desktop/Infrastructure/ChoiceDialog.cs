using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Parley.Desktop.Infrastructure;

internal static class ChoiceDialog
{
    internal static async Task<int> ShowAsync(Window owner, (string Title, string Body) text, params string[] options)
    {
        var dialog = new Window
        {
            Title = text.Title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8 };
        var body = new TextBlock { Text = text.Body, TextWrapping = TextWrapping.Wrap };
        dialog.Content = new StackPanel { Spacing = 18, Margin = new Avalonia.Thickness(20), Children = { body, buttons } };
        for (var i = 0; i < options.Length; i++)
        {
            var choice = i;
            var button = new Button { Content = options[i], IsCancel = i == options.Length - 1 };
            button.Click += (_, _) => dialog.Close((int?)choice);
            buttons.Children.Add(button);
        }

        return await dialog.ShowDialog<int?>(owner) ?? -1;
    }
}
