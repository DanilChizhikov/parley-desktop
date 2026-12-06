using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Parley.Desktop.Chat;

internal sealed record AttachmentPreview(string Name, byte[]? Thumbnail = null)
{
    internal static byte[]? Encode(byte[] source)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var size = codec.Info;
        if (size.Width <= 0 || size.Height <= 0 || (long)size.Width * size.Height > 25_000_000)
        {
            return null;
        }

        using var stream = new MemoryStream(source, writable: false);
        using var bitmap = size.Width >= size.Height
            ? Bitmap.DecodeToWidth(stream, Math.Min(160, size.Width), BitmapInterpolationMode.MediumQuality)
            : Bitmap.DecodeToHeight(stream, Math.Min(160, size.Height), BitmapInterpolationMode.MediumQuality);
        using var output = new MemoryStream();
        var encoder = new JpegBitmapEncoderOptions();
        bitmap.Save(output, encoder);
        return output.Length <= 32_000 ? output.ToArray() : null;
    }

    internal Image? CreateImage(double maxSize)
    {
        if (Thumbnail is not { Length: > 0 and <= 32_000 } thumbnail)
        {
            return null;
        }

        Bitmap? bitmap = null;
        var image = new Image { MaxWidth = maxSize, MaxHeight = maxSize, Stretch = Stretch.Uniform };
        Avalonia.Automation.AutomationProperties.SetName(image, Name);
        image.AttachedToVisualTree += (_, _) =>
        {
            try
            {
                using var bytes = SKData.CreateCopy(thumbnail);
                using var codec = SKCodec.Create(bytes);
                if (codec is null || codec.Info.Width > 160 || codec.Info.Height > 160)
                {
                    return;
                }

                using var input = new MemoryStream(thumbnail, writable: false);
                bitmap = new Bitmap(input);
                image.Source = bitmap;
            }
            catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException)
            {
            }
        };
        image.DetachedFromVisualTree += (_, _) =>
        {
            image.Source = null;
            bitmap?.Dispose();
            bitmap = null;
        };
        return image;
    }
}
