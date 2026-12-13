using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Parley.Desktop.Chat.Cards;

internal class RequestCard : Grid
{
    protected StackPanel Body { get; } = new() { Spacing = 10, Margin = new Thickness(14, 0, 14, 12) };

    internal RequestCard()
    {
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        var scroll = new ScrollViewer { Content = Body };
        SetRow(scroll, 1);
        Children.Add(scroll);
    }

    internal void SetHeader(Control header)
    {
        header.Margin = new Thickness(14, 12, 14, 10);
        Children.Add(header);
    }

    internal void AddContent(Control content) => Body.Children.Add(content);

    internal void SetActions(Control actions)
    {
        var footer = new Border { Child = actions, Padding = new Thickness(14, 10) };
        footer.Classes.Add("dialog-footer");
        SetRow(footer, 2);
        Children.Add(footer);
    }
}
