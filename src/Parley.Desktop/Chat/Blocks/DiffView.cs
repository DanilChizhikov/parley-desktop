using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class DiffView
{
    internal static Control Create(DiffDocument diff, string? title, Action? openFile = null)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(12, 6, 12, 6) };
        Control name = title is { Length: > 0 } && openFile is not null ? FileLink(title, openFile) : Label(title);
        var added = new TextBlock { Text = "+" + diff.Added.ToString(CultureInfo.CurrentCulture), FontFamily = Typography.Mono, FontSize = Typography.Small };
        added.Classes.Add("success");
        var removed = new TextBlock { Text = "−" + diff.Removed.ToString(CultureInfo.CurrentCulture), FontFamily = Typography.Mono, FontSize = Typography.Small };
        removed.Classes.Add("danger");
        Grid.SetColumn(added, 1);
        Grid.SetColumn(removed, 2);
        header.Children.Add(name);
        header.Children.Add(added);
        header.Children.Add(removed);
        var rows = new StackPanel();
        var gutterOffset = new TranslateTransform();
        if (diff.Lines.Count == 0)
        {
            var empty = Typography.Text(UiText.Get("DiffNoChanges"), "muted small");
            empty.Margin = new Thickness(12, 4, 12, 8);
            rows.Children.Add(empty);
        }

        for (var index = 0; index < diff.Lines.Count; index++)
        {
            var row = Row(diff.Lines[index], gutterOffset);
            rows.Children.Add(row);
        }

        if (diff.Truncated)
        {
            var more = Typography.Text(UiText.Get("DiffTruncated"), "muted small");
            more.Margin = new Thickness(12, 4, 12, 6);
            rows.Children.Add(more);
        }

        var scroller = new ScrollViewer
        {
            Content = rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MaxHeight = 460
        };
        scroller.ScrollChanged += (_, _) => gutterOffset.X = scroller.Offset.X;
        var divider = new Border();
        divider.Classes.Add("divider");
        Grid.SetRow(divider, 1);
        Grid.SetRow(scroller, 2);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { header, divider, scroller } };
        var card = new Border { Child = content };
        card.Classes.Add("code-block");
        card.Classes.Add("diff");
        return card;
    }

    private static TextBlock Label(string? title)
    {
        var label = new TextBlock { Text = title ?? UiText.Get("DiffCode"), TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Typography.Mono, FontSize = Typography.Small };
        label.Classes.Add("muted");
        return label;
    }

    private static Control FileLink(string title, Action open)
    {
        var link = new InlineLink(title) { FontFamily = Typography.Mono, FontSize = Typography.Small, TextTrimming = TextTrimming.CharacterEllipsis };
        link.Activated += open;
        return link;
    }

    private static Control Row(DiffLine line, TranslateTransform gutterOffset)
    {
        if (line.Kind == DiffLineKind.Hunk)
        {
            var hunk = new TextBlock { Text = line.Text, FontFamily = Typography.Mono, FontSize = Typography.Caption, Margin = new Thickness(12, 3) };
            hunk.Classes.Add("muted");
            var hunkRow = new Border { Child = hunk };
            hunkRow.Classes.Add("diff-hunk");
            return hunkRow;
        }

        var oldNumber = Number(line.OldNumber);
        var newNumber = Number(line.NewNumber);
        var sign = new TextBlock
        {
            Text = line.Kind switch { DiffLineKind.Added => "+", DiffLineKind.Removed => "−", _ => " " },
            FontFamily = Typography.Mono, FontSize = Typography.Small, Width = 14
        };
        var text = new TextBlock { Text = line.Text.Length == 0 ? " " : line.Text.Replace("\t", "    ", StringComparison.Ordinal), FontFamily = Typography.Mono, FontSize = Typography.Small };
        Grid.SetColumn(newNumber, 1);
        Grid.SetColumn(sign, 2);
        Grid.SetColumn(text, 1);
        text.LineHeight = Typography.BodyLine;
        sign.LineHeight = Typography.BodyLine;
        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("36,36,Auto"), Children = { oldNumber, newNumber, sign } };
        var gutter = new Border { Child = numbers, Padding = new Thickness(0, 0, 6, 0), RenderTransform = gutterOffset };
        gutter[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyCodeSurfaceBrush");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { text, gutter } };
        var row = new Border { Child = grid, Padding = new Thickness(0, 0, 12, 0) };
        row.Classes.Add("diff-row");
        row.Classes.Set("added", line.Kind == DiffLineKind.Added);
        row.Classes.Set("removed", line.Kind == DiffLineKind.Removed);
        return row;
    }

    private static TextBlock Number(int value)
    {
        var number = new TextBlock
        {
            Text = value > 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty,
            FontFamily = Typography.Mono, FontSize = Typography.Caption, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        };
        number.Classes.Add("faint");
        return number;
    }
}
