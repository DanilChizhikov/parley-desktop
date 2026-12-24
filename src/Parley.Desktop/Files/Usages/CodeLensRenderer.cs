using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Files.Usages;

internal sealed class CodeLensRenderer : VisualLineElementGenerator, IDisposable
{
    internal const double LensHeight = 16;

    private readonly TextEditor _editor;
    private readonly TextView _view;
    private readonly Canvas _overlay;
    private readonly CodeLensCaretClip _caretClip;
    private readonly Cursor _hand = new(StandardCursorType.Hand);
    private readonly Dictionary<int, List<UsageSymbol>> _rows = [];
    private readonly Dictionary<(int Line, int Symbol), Button> _buttons = [];
    private readonly HashSet<(int Line, int Symbol)> _visible = [];
    private readonly List<(int Line, int Symbol)> _removed = [];
    private readonly List<Border> _underlines = [];

    private UsageIndex? _index;
    private string? _path;
    private UsageLocation? _hover;
    private bool _scheduled;
    private bool _disposed;

    internal event Action<int>? Clicked;

    internal CodeLensRenderer(TextEditor editor, Canvas overlay)
    {
        _editor = editor;
        _view = editor.TextArea.TextView;
        _overlay = overlay;
        _caretClip = new CodeLensCaretClip(_view);
        _view.VisualLinesChanged += OnLayoutChanged;
        _view.ScrollOffsetChanged += OnLayoutChanged;
        _view.SizeChanged += OnSizeChanged;
        _overlay.SizeChanged += OnSizeChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _view.VisualLinesChanged -= OnLayoutChanged;
        _view.ScrollOffsetChanged -= OnLayoutChanged;
        _view.SizeChanged -= OnSizeChanged;
        _overlay.SizeChanged -= OnSizeChanged;
        _view.ElementGenerators.Remove(this);
        _caretClip.Clear();
        ClearVisuals();
        _rows.Clear();
        _index = null;
        _hand.Dispose();
    }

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
        _caretClip.Clear();
        ClearVisuals();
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

        _view.Redraw();
        ScheduleRefresh();
    }

    internal void Hover(UsageLocation? location)
    {
        if (_hover == location)
        {
            return;
        }

        _hover = location;
        ScheduleRefresh();
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.VisualLine.FirstDocumentLine;
        return startOffset == line.Offset && _rows.ContainsKey(line.LineNumber) ? startOffset : -1;
    }

    public override VisualLineElement ConstructElement(int offset)
    {
        var spacer = new Border
        {
            Width = 0,
            Height = _view.DefaultLineHeight + LensHeight,
            IsHitTestVisible = false,
        };
        TextBlock.SetBaselineOffset(spacer, _view.DefaultBaseline + LensHeight);
        return new InlineObjectElement(0, spacer);
    }

    private void OnLayoutChanged(object? sender, EventArgs args) => ScheduleRefresh();

    private void OnSizeChanged(object? sender, SizeChangedEventArgs args) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        if (_disposed || _scheduled)
        {
            return;
        }

        _scheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _scheduled = false;
            if (!_disposed)
            {
                Refresh();
            }
        }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        if (!_view.VisualLinesValid || !_editor.IsVisible ||
            _view.TranslatePoint(default, _overlay) is not { } origin)
        {
            _caretClip.Clear();
            ClearVisuals();
            return;
        }

        var viewport = new Rect(origin, _view.Bounds.Size);
        _overlay.Clip = new RectangleGeometry(viewport);
        _visible.Clear();
        var lines = _view.VisualLines;
        var scroll = _view.ScrollOffset;
        for (var i = 0; i < lines.Count; i++)
        {
            var visual = lines[i];
            var line = visual.FirstDocumentLine;
            if (!_rows.TryGetValue(line.LineNumber, out var symbols) || visual.TextLines.Count == 0)
            {
                continue;
            }

            var textTop = visual.GetTextLineVisualYPosition(visual.TextLines[0], VisualYPosition.TextTop);
            var height = Math.Min(LensHeight, textTop - visual.VisualTop);
            if (height < Typography.Caption)
            {
                continue;
            }

            var y = origin.Y + textTop - scroll.Y - height;
            if (y + height <= viewport.Top || y >= viewport.Bottom)
            {
                continue;
            }

            var indent = 0;
            while (indent < line.Length && _editor.Document.GetCharAt(line.Offset + indent) is ' ' or '\t')
            {
                indent++;
            }

            var position = new TextViewPosition(line.LineNumber, indent + 1);
            var x = origin.X + _view.GetVisualPosition(position, VisualYPosition.LineTop).X - scroll.X;
            for (var index = 0; index < symbols.Count; index++)
            {
                var symbol = symbols[index];
                var key = (line.LineNumber, symbol.Id);
                _visible.Add(key);
                if (!_buttons.TryGetValue(key, out var button))
                {
                    button = CreateButton(symbol, symbols.Count > 1);
                    _buttons.Add(key, button);
                    _overlay.Children.Add(button);
                }

                button.IsVisible = true;
                button.Height = height;
                var measure = new Size(double.PositiveInfinity, height);
                button.Measure(measure);
                var width = button.DesiredSize.Width;
                Canvas.SetLeft(button, x);
                Canvas.SetTop(button, y);
                button.IsVisible = x + width > viewport.Left && x < viewport.Right;
                x += width + 10;
            }
        }

        RemoveHiddenButtons();
        _caretClip.Refresh(_rows.ContainsKey);
        RefreshHover(origin);
    }

    private Button CreateButton(UsageSymbol symbol, bool multiple)
    {
        var count = symbol.References.Count;
        var caption = UiText.Format(count == 1 ? "CodeUsageOne" : "CodeUsageMany", count);
        var text = multiple ? $"{symbol.Name} · {caption}" : caption;
        var button = new Button
        {
            Content = text,
            FontSize = Typography.Caption,
            FontWeight = FontWeight.Normal,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = _hand,
        };
        button.Classes.Add("quiet");
        button[!Button.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyMutedBrush");
        var label = $"{symbol.Name} · {caption}";
        LineIcon.Label(button, label);
        button.Click += (_, _) => Clicked?.Invoke(symbol.Id);
        return button;
    }

    private void RemoveHiddenButtons()
    {
        _removed.Clear();
        foreach (var pair in _buttons)
        {
            if (!_visible.Contains(pair.Key))
            {
                _removed.Add(pair.Key);
            }
        }

        for (var i = 0; i < _removed.Count; i++)
        {
            var key = _removed[i];
            var button = _buttons[key];
            _overlay.Children.Remove(button);
            _buttons.Remove(key);
        }
    }

    private void RefreshHover(Point origin)
    {
        ClearUnderlines();
        if (_hover is not { } hover || hover.Offset < 0 ||
            hover.Offset + hover.Length > _editor.Document.TextLength)
        {
            return;
        }

        var segment = new SimpleSegment(hover.Offset, hover.Length);
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(_view, segment))
        {
            var line = new Border { Width = rect.Width, Height = 1, IsHitTestVisible = false };
            line[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyInfoBrush");
            Canvas.SetLeft(line, origin.X + rect.Left);
            Canvas.SetTop(line, origin.Y + rect.Bottom - 1);
            _underlines.Add(line);
            _overlay.Children.Add(line);
        }
    }

    private void ClearUnderlines()
    {
        for (var i = 0; i < _underlines.Count; i++)
        {
            _overlay.Children.Remove(_underlines[i]);
        }

        _underlines.Clear();
    }

    private void ClearVisuals()
    {
        _overlay.Children.Clear();
        _buttons.Clear();
        _underlines.Clear();
        _visible.Clear();
        _removed.Clear();
    }
}
