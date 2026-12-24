using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace Parley.Desktop.Files.Usages;

internal sealed class CodeLensCaretClip
{
    private readonly TextView _view;
    private readonly Control? _layer;

    internal CodeLensCaretClip(TextView view)
    {
        _view = view;
        var marker = new Border();
        view.InsertLayer(marker, KnownLayer.Caret, LayerInsertionPosition.Below);
        var index = view.Layers.IndexOf(marker) + 1;
        _layer = index < view.Layers.Count ? view.Layers[index] : null;
        view.Layers.Remove(marker);
    }

    internal void Clear()
    {
        if (_layer is not null)
        {
            _layer.Clip = null;
        }
    }

    internal void Refresh(Func<int, bool> hasLens)
    {
        if (_layer is null)
        {
            return;
        }

        if (!_view.VisualLinesValid || _view.Bounds.Width <= 0 || _view.Bounds.Height <= 0)
        {
            Clear();
            return;
        }

        GeometryGroup? clip = null;
        var lines = _view.VisualLines;
        var scroll = _view.ScrollOffset.Y;
        var height = _view.Bounds.Height;
        var width = _view.Bounds.Width;
        var start = 0d;
        for (var i = 0; i < lines.Count; i++)
        {
            var visual = lines[i];
            if (!hasLens(visual.FirstDocumentLine.LineNumber) || visual.TextLines.Count == 0)
            {
                continue;
            }

            var textLine = visual.TextLines[0];
            var bottom = visual.GetTextLineVisualYPosition(textLine, VisualYPosition.LineBottom);
            var codeTop = bottom - _view.DefaultLineHeight;
            if (codeTop - visual.VisualTop < CodeLensRenderer.LensHeight - 1)
            {
                continue;
            }

            var gapTop = Math.Clamp(visual.VisualTop - scroll, 0, height);
            var gapBottom = Math.Clamp(codeTop - scroll, 0, height);
            if (gapBottom <= gapTop)
            {
                continue;
            }

            clip ??= new GeometryGroup { FillRule = FillRule.NonZero };
            if (gapTop > start)
            {
                var band = new Rect(0, start, width, gapTop - start);
                var geometry = new RectangleGeometry(band);
                clip.Children.Add(geometry);
            }

            start = Math.Max(start, gapBottom);
        }

        if (clip is not null && start < height)
        {
            var band = new Rect(0, start, width, height - start);
            var geometry = new RectangleGeometry(band);
            clip.Children.Add(geometry);
        }

        _layer.Clip = clip;
    }
}
