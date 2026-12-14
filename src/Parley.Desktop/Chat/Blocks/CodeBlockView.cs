using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class CodeBlockView
{
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromMilliseconds(1200);

    internal static Control Create(string source, string? language, bool error = false)
    {
        Control body = !error && language is { Length: > 0 } && language != "text" && ChatCodeEditor.Create(source, language) is { } editor
            ? editor
            : Plain(source, error);
        var label = string.IsNullOrWhiteSpace(language) ? UiText.Get(error ? "CodeError" : "CodeBlock") : language;
        return Frame(source, label, body, error);
    }

    internal static Control Frame(string copyText, string label, Control body, bool error = false)
    {
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("caption");
        name.Classes.Set("danger", error);
        var copy = CopyButton(copyText);
        Grid.SetColumn(copy, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, copy }, Margin = new Thickness(12, 2, 4, 0) };
        var scroller = new ScrollViewer
        {
            Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MaxHeight = 420,
            Padding = new Thickness(12, 2, 12, 10)
        };
        var content = new StackPanel { Children = { header, scroller } };
        var card = new Border { Child = content };
        card.Classes.Add("code-block");
        card.Classes.Set("error", error);
        return card;
    }

    internal static SelectableTextBlock Plain(string source, bool error)
    {
        var text = new SelectableTextBlock
        {
            Text = source, FontFamily = Typography.Mono, FontSize = Typography.Small, LineHeight = 18,
            TextWrapping = error ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        text.Classes.Set("danger", error);
        return text;
    }

    internal static Button CopyButton(string text) => CopyButton(() => text);

    internal static Button CopyButton(Func<string> text)
    {
        var icon = new LineIcon { Data = IconGeometry.Copy, Width = 13, Height = 13 };
        var label = new TextBlock { Text = UiText.Get("Copied"), IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        label.Classes.Add("caption");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, label } };
        var button = new Button { Content = content, MinHeight = 24, Height = 24, Padding = new Thickness(6, 0) };
        button.Classes.Add("quiet");
        button.Classes.Add("subtle");
        var tip = UiText.Get("CopyCode");
        LineIcon.Label(button, tip);
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button)?.Clipboard is not { } clipboard)
            {
                return;
            }

            await clipboard.SetTextAsync(text());
            icon.Data = IconGeometry.Check;
            label.IsVisible = true;
            DispatcherTimer.RunOnce(() =>
            {
                icon.Data = IconGeometry.Copy;
                label.IsVisible = false;
            }, CopiedFeedback);
        };
        return button;
    }
}
