using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat;

internal sealed class DraftColorizer : DocumentColorizingTransformer
{
    private readonly TextEditor _editor;
    private IReadOnlyList<DraftSpan> _spans = [];
    private int _caret = -1;

    internal DraftColorizer(TextEditor editor)
    {
        _editor = editor;
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.AcceptsTab = false;
        editor.Document.UndoStack.SizeLimit = 100;
        editor.TextArea.TextView.LineTransformers.Add(this);
        editor.TextChanged += (_, _) =>
        {
            _spans = DraftMarkdown.Parse(editor.Text);
            Refresh();
        };
        editor.TextArea.Caret.PositionChanged += (_, _) => Refresh();
        editor.GotFocus += (_, _) => Refresh();
        editor.LostFocus += (_, _) => Refresh();
    }

    protected override void ColorizeLine(DocumentLine line)
    {
        for (var i = 0; i < _spans.Count; i++)
        {
            var span = _spans[i];
            if (span.End <= line.Offset || span.Start >= line.EndOffset)
            {
                continue;
            }

            void Apply(int from, int to, Action<VisualLineElement> change)
            {
                var start = Math.Max(from, line.Offset);
                var end = Math.Min(to, line.EndOffset);
                if (start < end)
                {
                    ChangeLinePart(start, end, change);
                }
            }

            if (!span.Editing(_caret))
            {
                Apply(span.Start, span.ContentStart, Conceal);
                Apply(span.ContentEnd, span.End, Conceal);
            }
            if (span.Bullet)
            {
                Apply(span.Start, span.Start + 1, element => element.TextRunProperties.SetForegroundBrush(Brushes.Gray));
                continue;
            }

            Apply(span.ContentStart, span.ContentEnd, element => Format(element, span));
        }
    }

    private static void Conceal(VisualLineElement element)
    {
        element.TextRunProperties.SetForegroundBrush(Brushes.Transparent);
        element.TextRunProperties.SetFontRenderingEmSize(0.01);
    }

    private static void Format(VisualLineElement element, DraftSpan span)
    {
        var properties = element.TextRunProperties;
        var old = properties.Typeface;
        var family = span.Code ? Typography.Mono : old.FontFamily;
        var style = span.Italic ? FontStyle.Italic : old.Style;
        var weight = span.Bold ? FontWeight.Bold : old.Weight;
        var typeface = new Typeface(family, style, weight);
        properties.SetTypeface(typeface);
        if (span.Heading)
        {
            properties.SetFontRenderingEmSize(15);
        }
        if (span.Link)
        {
            properties.SetTextDecorations(TextDecorations.Underline);
        }
        if (span.Code)
        {
            var background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
            properties.SetBackgroundBrush(background);
        }
    }

    private void Refresh()
    {
        _caret = _editor.IsKeyboardFocusWithin ? _editor.CaretOffset : -1;
        _editor.TextArea.TextView.Redraw();
    }
}
