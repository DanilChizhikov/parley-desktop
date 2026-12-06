using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal static class ChatMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePipeTables().UseTaskLists().Build();

    internal static Control Render(string markdown, Action<ChatFileLink>? openFile = null)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        var panel = new StackPanel { Spacing = 8 };
        AddBlocks(document, panel, openFile);
        return panel;
    }

    internal static SelectableTextBlock Plain(string? text = null) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = Typography.Body, LineHeight = Typography.BodyLine };

    private static void AddBlocks(ContainerBlock blocks, StackPanel panel, Action<ChatFileLink>? openFile)
    {
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            switch (block)
            {
                case CodeBlock code:
                    var source = code.Lines.ToString();
                    var diff = code is FencedCodeBlock { Info: "diff" or "patch" };
                    var language = code is FencedCodeBlock { ClosingFencedCharCount: > 0 } fence ? fence.Info : null;
                    panel.Children.Add(RenderCode(source, diff, language));
                    break;
                case Table table:
                    panel.Children.Add(RenderTable(table, openFile));
                    break;
                case ListBlock list:
                    RenderList(list, panel, openFile);
                    break;
                case QuoteBlock quote:
                    var quoted = new StackPanel { Spacing = 6 };
                    AddBlocks(quote, quoted, openFile);
                    var card = new Border { Child = quoted };
                    card.Classes.Add("quote");
                    panel.Children.Add(card);
                    break;
                case ThematicBreakBlock:
                    var divider = new Border();
                    divider.Classes.Add("divider");
                    panel.Children.Add(divider);
                    break;
                case LeafBlock leaf when leaf.Inline is { } content:
                    var text = Plain();
                    if (leaf is HeadingBlock heading)
                    {
                        text.FontSize = heading.Level switch { 1 => 18, 2 => 16, 3 => Typography.Title, _ => Typography.Body };
                        text.LineHeight = heading.Level switch { 1 => 26, 2 => 24, 3 => 22, _ => Typography.BodyLine };
                        text.FontWeight = FontWeight.SemiBold;
                        text.Margin = index == 0 ? default : new Thickness(0, 6, 0, 0);
                    }

                    AddInlines(content, text.Inlines!, openFile);
                    panel.Children.Add(text);
                    break;
                case ContainerBlock nested:
                    AddBlocks(nested, panel, openFile);
                    break;
            }
        }
    }

    internal static Control RenderCode(string source, bool diff, string? language = null)
    {
        if (diff)
        {
            var document = Presentation.UnifiedDiffParser.LooksLikeDiff(source)
                ? Presentation.UnifiedDiffParser.Parse(source)
                : Presentation.UnifiedDiffParser.Parse("@@ -1 +1 @@\n" + source);
            return Blocks.DiffView.Create(document, language is { Length: > 0 } && language is not ("diff" or "patch") ? language : null);
        }

        return Blocks.CodeBlockView.Create(source.TrimEnd('\n'), language);
    }

    private static Control RenderTable(Table table, Action<ChatFileLink>? openFile)
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 5 };
        for (var index = 0; index < table.ColumnDefinitions.Count; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star) { MinWidth = 70 });
        }

        for (var rowIndex = 0; rowIndex < Math.Min(table.Count, 200); rowIndex++)
        {
            var row = (TableRow)table[rowIndex];
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < Math.Min(row.Count, grid.ColumnDefinitions.Count); column++)
            {
                var cell = (TableCell)row[column];
                var view = new StackPanel { Spacing = 4 };
                AddBlocks(cell, view, openFile);
                if (row.IsHeader)
                {
                    view.Classes.Add("table-header");
                }
                Grid.SetColumn(view, column);
                Grid.SetRow(view, rowIndex);
                grid.Children.Add(view);
            }
        }

        var scroller = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var result = new Border { Child = scroller, Padding = new Thickness(12, 8) };
        result.Classes.Add("table");
        return result;
    }

    private static void RenderList(ListBlock list, StackPanel panel, Action<ChatFileLink>? openFile)
    {
        _ = int.TryParse(list.OrderedStart, out var start);
        for (var index = 0; index < list.Count; index++)
        {
            if (list[index] is not ListItemBlock item)
            {
                continue;
            }

            Control marker = TaskMarker(item) ?? new TextBlock
            {
                Text = list.IsOrdered ? $"{start + index}." : "•", FontSize = Typography.Body, LineHeight = Typography.BodyLine,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0)
            };
            marker.Classes.Add("muted");
            var content = new StackPanel { Spacing = 4 };
            AddBlocks(item, content, openFile);
            Grid.SetColumn(content, 1);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), Children = { marker, content } };
            panel.Children.Add(row);
        }
    }

    private static Control? TaskMarker(ListItemBlock item)
    {
        if (item.Count == 0 || item[0] is not ParagraphBlock { Inline.FirstChild: TaskList task })
        {
            return null;
        }

        var icon = new LineIcon
        {
            Data = task.Checked ? IconGeometry.CircleCheck : IconGeometry.Circle, Width = 15, Height = 15,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 3, 0, 0)
        };
        icon.Classes.Set("success", task.Checked);
        return icon;
    }

    private static void AddInlines(ContainerInline container, InlineCollection target, Action<ChatFileLink>? openFile)
    {
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;
                case CodeInline code when openFile is not null && ChatFileLink.Parse(code.Content) is { Line: > 0 } codePath:
                    target.Add(FileLink(codePath, code.Content, openFile));
                    break;
                case CodeInline code:
                    var codeRun = new Run(code.Content) { FontFamily = Typography.Mono, FontSize = Typography.Small };
                    codeRun[!Run.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyInlineCodeBrush");
                    target.Add(codeRun);
                    break;
                case LineBreakInline { IsHard: true }:
                    target.Add(new LineBreak());
                    break;
                case LineBreakInline:
                    target.Add(new Run(" "));
                    break;
                case TaskList:
                    break;
                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                    AddInlines(emphasis, span.Inlines, openFile);
                    target.Add(span);
                    break;
                case LinkInline link when !link.IsImage && Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) &&
                    uri.Scheme is "http" or "https":
                    var label = string.Concat(link.OfType<LiteralInline>().Select(value => value.Content.ToString()));
                    var web = new InlineLink(label.Length == 0 ? uri.AbsoluteUri : label);
                    ToolTip.SetTip(web, uri.AbsoluteUri);
                    web.Activated += () => OpenUri(web, uri);
                    target.Add(new InlineUIContainer { Child = web });
                    break;
                case LinkInline { IsImage: false } link when openFile is not null && ChatFileLink.Parse(link.Url) is { } path:
                    var title = string.Concat(link.OfType<LiteralInline>().Select(value => value.Content.ToString()));
                    target.Add(FileLink(path, title.Length == 0 ? path.Path : title, openFile));
                    break;
                case ContainerInline nested:
                    AddInlines(nested, target, openFile);
                    break;
            }
        }
    }

    private static InlineUIContainer FileLink(ChatFileLink link, string label, Action<ChatFileLink> open)
    {
        var file = new InlineLink(label) { FontFamily = Typography.Mono, FontSize = Typography.Small };
        ToolTip.SetTip(file, link.Path);
        file.Activated += () => open(link);
        return new InlineUIContainer { Child = file };
    }

    private static void OpenUri(Control source, Uri uri)
    {
        if (TopLevel.GetTopLevel(source)?.Launcher is { } launcher)
        {
            _ = launcher.LaunchUriAsync(uri);
        }
    }
}
