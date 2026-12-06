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
                    var quoted = new StackPanel { Spacing = 6, Margin = new Thickness(8, 0) };
                    AddBlocks(quote, quoted, openFile);
                    var card = new Border { Child = quoted };
                    card.Classes.Add("inset");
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
        var code = Plain();
        code.FontFamily = Typography.Mono;
        code.FontSize = 12;
        code.LineHeight = 18;
        if (diff)
        {
            var lines = source.Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                var run = new Run(line);
                var resource = line.StartsWith('+') ? "ParleySuccessBrush" :
                    line.StartsWith('-') ? "ParleyDangerBrush" : null;
                if (resource is not null)
                {
                    run[!Run.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(resource);
                }

                code.Inlines!.Add(run);
                if (index + 1 < lines.Length)
                {
                    code.Inlines.Add(new LineBreak());
                }
            }
        }
        else
        {
            code.Text = source;
        }

        var copyIcon = new LineIcon { Data = IconGeometry.Copy, Width = 13, Height = 13 };
        var copy = new Button { Content = copyIcon };
        copy.Classes.Add("quiet");
        copy.Classes.Add("icon");
        LineIcon.Label(copy, UiText.Get("CopyCode"));
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(copy)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(source);
                copyIcon.Data = IconGeometry.Check;
                LineIcon.Label(copy, UiText.Get("CopiedCode"));
            }
        };
        var name = new TextBlock { Text = string.IsNullOrWhiteSpace(language) ? UiText.Get(diff ? "DiffCode" : "CodeBlock") : language, VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("caption");
        Grid.SetColumn(copy, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, copy } };
        Control codeView = !diff && language is { Length: > 0 } ? ChatCodeEditor.Create(source, language) ?? (Control)code : code;
        var content = new StackPanel { Spacing = 2, Children = { header, codeView } };
        var card = new Border { Child = content, Padding = new Thickness(10, 3, 6, 9) };
        card.Classes.Add("inset");
        return card;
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
                Grid.SetColumn(view, column);
                Grid.SetRow(view, rowIndex);
                grid.Children.Add(view);
            }
        }

        var result = new Border { Child = grid, Padding = new Thickness(8) };
        result.Classes.Add("inset");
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

            var marker = new TextBlock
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
                    target.Add(codeRun);
                    break;
                case LineBreakInline { IsHard: true }:
                    target.Add(new LineBreak());
                    break;
                case LineBreakInline:
                    target.Add(new Run(" "));
                    break;
                case TaskList task:
                    target.Add(new Run(task.Checked ? "☑ " : "☐ "));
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
