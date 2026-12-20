using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Parley.Desktop.Chat;

internal static class DraftMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

    internal static IReadOnlyList<DraftSpan> Parse(string source)
    {
        var spans = new List<DraftSpan>();
        var document = Markdown.Parse(source, Pipeline);
        foreach (var node in document.Descendants())
        {
            var start = node.Span.Start;
            var end = node.Span.End + 1;
            if (start < 0 || end <= start || end > source.Length)
            {
                continue;
            }

            var span = new DraftSpan(start, end);
            switch (node)
            {
                case EmphasisInline emphasis:
                    var count = emphasis.DelimiterCount;
                    spans.Add(span with { Prefix = count, Suffix = count, Bold = count >= 2, Italic = count == 1 });
                    break;
                case CodeInline code:
                    spans.Add(span with { Code = true, Prefix = code.DelimiterCount, Suffix = code.DelimiterCount });
                    break;
                case FencedCodeBlock fence:
                    var first = source.IndexOf('\n', start, end - start);
                    var last = source.LastIndexOf('\n', end - 1, end - start);
                    var closed = fence.ClosingFencedCharCount > 0 && last > first;
                    spans.Add(span with { Code = true, Prefix = first < 0 ? 0 : first + 1 - start, Suffix = closed ? end - last : 0 });
                    break;
                case LinkInline { IsImage: false } when source[start] == '[':
                    var close = source.IndexOf("](", start, end - start, StringComparison.Ordinal);
                    if (close > start)
                    {
                        spans.Add(span with { Link = true, Prefix = 1, Suffix = end - close });
                    }
                    break;
                case HeadingBlock heading:
                    var prefix = source[start] == '#' ? Math.Min(end - start, heading.Level + 1) : 0;
                    spans.Add(span with { Heading = true, Bold = true, Prefix = prefix });
                    break;
                case QuoteBlock:
                    spans.Add(span with { Italic = true });
                    break;
                case ListItemBlock:
                    spans.Add(span with { Bullet = true });
                    break;
            }
        }
        return spans;
    }
}
