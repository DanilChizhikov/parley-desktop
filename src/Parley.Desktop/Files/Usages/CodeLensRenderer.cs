using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.Document;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Files.Usages;

internal sealed class CodeLensRenderer(TextEditor editor) : VisualLineElementGenerator, IBackgroundRenderer
{
    internal const double LensHeight = 16;

    private readonly Dictionary<int, List<UsageSymbol>> _rows = [];
    private readonly List<(Rect Bounds, int Id)> _targets = [];

    private UsageIndex? _index;
    private string? _path;
    private UsageLocation? _hover;

    public KnownLayer Layer => KnownLayer.Background;

    internal void Set(UsageIndex? index, string? path)
    {
        if (ReferenceEquals(_index, index) && string.Equals(_path, path, StringComparison.Ordinal))
        {
            return;
        }

        _index = index;
        _path = path;
        _hover = null;
        _rows.Clear();
        _targets.Clear();
        if (index is not null && path is not null && index.Document(path) is { } document)
        {
            for (var i = 0; i < document.Declarations.Count; i++)
            {
                var declaration = document.Declarations[i];
                var symbol = index.Symbol(declaration.SymbolId);
                if (symbol is null)
                {
                    continue;
                }

                var line = declaration.Location.Line;
                if (!_rows.TryGetValue(line, out var row))
                {
                    row = [];
                    _rows.Add(line, row);
                }

                row.Add(symbol);
            }
        }

        editor.TextArea.TextView.Redraw();
    }

    internal void Hover(UsageLocation? location)
    {
        if (_hover == location)
        {
            return;
        }

        _hover = location;
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    internal int? Hit(Point point)
    {
        for (var i = 0; i < _targets.Count; i++)
        {
            var target = _targets[i];
            if (target.Bounds.Contains(point))
            {
                return target.Id;
            }
        }

        return null;
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.VisualLine.FirstDocumentLine;
        return startOffset == line.Offset && _rows.ContainsKey(line.LineNumber) ? startOffset : -1;
    }

    public override VisualLineElement ConstructElement(int offset)
    {
        var view = editor.TextArea.TextView;
        var spacer = new Border
        {
            Width = 0,
            Height = view.DefaultLineHeight + LensHeight,
            IsHitTestVisible = false,
        };
        TextBlock.SetBaselineOffset(spacer, view.DefaultBaseline + LensHeight);
        return new InlineObjectElement(0, spacer);
    }

    public void Draw(TextView textView, DrawingContext context)
    {
        _targets.Clear();
        if (!textView.VisualLinesValid || !editor.TryFindResource("ParleyFaintBrush", out var resource) || resource is not IBrush brush)
        {
            return;
        }

        if (_hover is { } hover && hover.Offset >= 0 &&
            hover.Offset + hover.Length <= editor.Document.TextLength &&
            editor.TryFindResource("ParleyInfoBrush", out var hoverResource) && hoverResource is IBrush hoverBrush)
        {
            var segment = new SimpleSegment(hover.Offset, hover.Length);
            var pen = new Pen(hoverBrush, 1);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                var start = new Point(rect.Left, rect.Bottom - 1);
                var end = new Point(rect.Right, rect.Bottom - 1);
                context.DrawLine(pen, start, end);
            }
        }

        var lines = textView.VisualLines;
        var scroll = textView.ScrollOffset;
        var typeface = Typeface.Default;
        for (var index = 0; index < lines.Count; index++)
        {
            var visual = lines[index];
            var line = visual.FirstDocumentLine;
            if (!_rows.TryGetValue(line.LineNumber, out var symbols) || visual.Height < textView.DefaultLineHeight + LensHeight - 1)
            {
                continue;
            }

            var indent = 0;
            while (indent < line.Length && editor.Document.GetCharAt(line.Offset + indent) is ' ' or '\t')
            {
                indent++;
            }

            var position = new TextViewPosition(line.LineNumber, indent + 1);
            var x = textView.GetVisualPosition(position, VisualYPosition.LineTop).X - scroll.X;
            var y = visual.VisualTop - scroll.Y;
            for (var i = 0; i < symbols.Count; i++)
            {
                var symbol = symbols[i];
                var count = symbol.References.Count;
                var caption = UiText.Format(count == 1 ? "CodeUsageOne" : "CodeUsageMany", count);
                if (symbols.Count > 1)
                {
                    caption = $"{symbol.Name} · {caption}";
                }

                var formatted = new FormattedText(caption, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, brush);
                var origin = new Point(x, y + Math.Max(0, (LensHeight - formatted.Height) / 2));
                context.DrawText(formatted, origin);
                var bounds = new Rect(x, y, formatted.Width, LensHeight);
                _targets.Add((bounds, symbol.Id));
                x += formatted.Width + 10;
            }
        }
    }
}
