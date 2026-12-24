using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Parley.Desktop.Chat;

internal sealed record AttachmentPreview(string Name, byte[]? Thumbnail = null)
{
    internal const int MaximumImageBytes = 8 * 1024 * 1024;
    private const long MaximumPixels = 25_000_000;

    public byte[]? ImageData { get; init; }
    public string? Origin { get; init; }
    public string? AssetId { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public bool Unavailable { get; init; }
    internal ChatImageStore? Storage { get; init; }
    internal bool IsImage => ImageData is not null || Thumbnail is not null || Origin is not null || AssetId is not null || Unavailable;
    internal bool HasOriginal => ImageData is not null || AssetId is not null;
    internal byte[]? ViewData => ImageData ?? Thumbnail;

    internal PixelSize? DisplaySize => PixelWidth > 0 && PixelHeight > 0 ? new PixelSize(PixelWidth, PixelHeight) : Dimensions(ViewData);

    internal Task<byte[]?> LoadOriginalAsync(CancellationToken token) => AssetId is { } id && Storage is { } store
        ? store.ReadAsync(id, false, token) : Task.FromResult(ViewData);

    internal Task<byte[]?> LoadThumbnailAsync(CancellationToken token) => AssetId is { } id && Storage is { } store
        ? store.ReadAsync(id, true, token) : Task.FromResult(Thumbnail ?? ImageData);

    internal static AttachmentPreview FromAttachment(ChatAttachment attachment)
    {
        var image = attachment.Image?.Data.ToArray();
        return new AttachmentPreview(attachment.Name, attachment.Thumbnail) { ImageData = image };
    }

    internal static byte[]? Decode(string encoded)
    {
        if (encoded.Length > (MaximumImageBytes + 2L) / 3 * 4)
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(encoded);
            return bytes.Length is > 0 and <= MaximumImageBytes ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    internal static PixelSize? Dimensions(byte[]? source)
    {
        if (source is not { Length: > 0 and <= MaximumImageBytes })
        {
            return null;
        }

        try
        {
            using var data = SKData.CreateCopy(source);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
                (long)codec.Info.Width * codec.Info.Height > MaximumPixels)
            {
                return null;
            }

            return new PixelSize(codec.Info.Width, codec.Info.Height);
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
    internal static byte[]? Encode(byte[] source)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var size = codec.Info;
        if (size.Width <= 0 || size.Height <= 0 || (long)size.Width * size.Height > MaximumPixels)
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
        var source = Thumbnail is { Length: > 0 and <= 32_000 } ? Thumbnail : ImageData;
        var dimensions = Dimensions(source);
        if (source is null || dimensions is not { } size)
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
                if (bitmap is not null)
                {
                    return;
                }

                using var input = new MemoryStream(source, writable: false);
                var limit = Math.Max(1, (int)Math.Ceiling(maxSize * 2));
                bitmap = size.Width >= size.Height
                    ? Bitmap.DecodeToWidth(input, Math.Min(limit, size.Width), BitmapInterpolationMode.MediumQuality)
                    : Bitmap.DecodeToHeight(input, Math.Min(limit, size.Height), BitmapInterpolationMode.MediumQuality);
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
