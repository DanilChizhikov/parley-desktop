using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class ImageStrip
{
    private const double MaximumHeight = 220;

    internal static Control Create(IReadOnlyList<(string MediaType, string Data)> images)
    {
        var panel = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        for (var index = 0; index < images.Count; index++)
        {
            panel.Children.Add(Image(images[index].Data));
        }

        return panel;
    }

    private static Control Image(string data)
    {
        try
        {
            var bytes = Convert.FromBase64String(data);
            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            var image = new Image { Source = bitmap, MaxHeight = MaximumHeight, MaxWidth = 520, Stretch = Stretch.Uniform };
            var frame = new Border { Child = image, Padding = new Thickness(4) };
            frame.Classes.Add("attachment-card");
            ToolTip.SetTip(frame, $"{bitmap.PixelSize.Width} × {bitmap.PixelSize.Height}");
            return frame;
        }
        catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return Typography.Text(UiText.Get("ImageUnavailable"), "muted small");
        }
    }
}
