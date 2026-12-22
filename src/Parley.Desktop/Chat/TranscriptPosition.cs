using Avalonia;
using Avalonia.Controls;

namespace Parley.Desktop.Chat;

internal sealed class TranscriptPosition
{
    private readonly ScrollViewer _scroll;

    internal Vector? SavedOffset => _restoring ? _pending :
        _scroll.Offset.Y + _scroll.Viewport.Height >= _scroll.Extent.Height - 1 ? null : _scroll.Offset;

    private Vector? _pending;
    private bool _restoring;

    internal TranscriptPosition(ScrollViewer scroll)
    {
        _scroll = scroll;
        scroll.BringIntoViewOnFocusChange = false;
        scroll.ScrollChanged += OnScrollChanged;
    }

    internal void Restore(Vector? offset)
    {
        _pending = offset;
        if (!_restoring)
        {
            _restoring = true;
            _scroll.LayoutUpdated += RestoreAfterLayout;
        }
    }

    private void RestoreAfterLayout(object? sender, EventArgs args)
    {
        if (_scroll.Viewport.Height <= 0 || !_scroll.IsEffectivelyVisible)
        {
            return;
        }

        _scroll.LayoutUpdated -= RestoreAfterLayout;
        _restoring = false;
        if (_pending is { } offset)
        {
            _scroll.Offset = offset;
        }
        else
        {
            _scroll.ScrollToEnd();
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs args)
    {
        if (_restoring || args.Source != _scroll || args.ExtentDelta.Y == 0 && args.ViewportDelta.Y == 0)
        {
            return;
        }

        var previousEnd = _scroll.Extent.Height - args.ExtentDelta.Y - (_scroll.Viewport.Height - args.ViewportDelta.Y);
        var previousOffset = _scroll.Offset.Y - args.OffsetDelta.Y;
        if (previousEnd - previousOffset <= 1 && args.OffsetDelta.Y >= 0 && SavedOffset is not null)
        {
            _scroll.ScrollToEnd();
        }
    }
}
