using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat;

internal sealed class InlineLink : TextBlock
{
    internal event Action? Activated;

    internal InlineLink(string label)
    {
        Text = label;
        FontSize = Typography.Body;
        LineHeight = Typography.BodyLine;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
        this[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ParleyInfoBrush");
        PointerEntered += (_, _) => TextDecorations = Avalonia.Media.TextDecorations.Underline;
        PointerExited += (_, _) => TextDecorations = null;
        PointerReleased += (_, args) =>
        {
            if (args.InitialPressMouseButton == MouseButton.Left)
            {
                Activated?.Invoke();
                args.Handled = true;
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key is Key.Enter or Key.Space)
            {
                Activated?.Invoke();
                args.Handled = true;
            }
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        var baseline = TextLayout.Baseline;
        if (Math.Abs(BaselineOffset - baseline) > 0.01)
        {
            BaselineOffset = baseline;
        }

        return size;
    }
}
