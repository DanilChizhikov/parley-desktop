using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat.Cards;

internal static class RequestCardParts
{
    internal static Control Header(Geometry icon, string title, string iconClass)
    {
        var glyph = new LineIcon { Data = icon, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        glyph.Classes.Add(iconClass);
        var text = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.FontSize = 13.5;
        text.FontWeight = FontWeight.SemiBold;
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var iconBox = new Border { Child = glyph, Width = 28, Height = 28, CornerRadius = new CornerRadius(8) };
        iconBox.Classes.Add("dialog-icon");
        iconBox.Classes.Add(iconClass);
        Grid.SetColumn(text, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { iconBox, text } };
    }

    internal static TextBlock Description(string? text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsVisible = !string.IsNullOrWhiteSpace(text) };
        block.Classes.Add("muted");
        return block;
    }

    internal static WrapPanel Actions()
    {
        return new WrapPanel { ItemSpacing = 6, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
    }

    internal static Button Action(string label, string style)
    {
        var button = new Button { Content = label };
        if (style.Length > 0)
        {
            button.Classes.Add(style);
        }

        return button;
    }

    internal static Grid FeedbackRow((string Placeholder, string Action) text, Action<string> submit, bool allowEmpty = false)
    {
        var input = new TextBox { PlaceholderText = text.Placeholder };
        input.Classes.Add("compact");
        var send = new Button { Content = text.Action, IsEnabled = allowEmpty };
        send.Classes.Add("small");
        input.TextChanged += (_, _) => send.IsEnabled = allowEmpty || !string.IsNullOrWhiteSpace(input.Text);
        send.Click += (_, _) => submit(input.Text?.Trim() ?? string.Empty);
        input.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter && args.KeyModifiers == KeyModifiers.None && send.IsEnabled)
            {
                args.Handled = true;
                submit(input.Text?.Trim() ?? string.Empty);
            }
        };
        Grid.SetColumn(send, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, RowSpacing = 6, Children = { input, send } };
        row.SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 340;
            Grid.SetColumn(send, compact ? 0 : 1);
            Grid.SetRow(send, compact ? 1 : 0);
        };
        row.RowDefinitions = new RowDefinitions("Auto,Auto");
        return row;
    }

    internal static void Lock(Control card)
    {
        card.IsEnabled = false;
        card.Opacity = 0.6;
    }
}
