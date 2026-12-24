using System.Security.Cryptography;
using Parley.Desktop.Infrastructure;
using SkiaSharp;

namespace Parley.Desktop.Chat;

internal sealed class ChatImageStore(string directory)
{
    private const int MaximumThumbnailBytes = 32_000;
    private const int ThumbnailSide = 160;
    private const int MaximumPixels = 25_000_000;
    private static readonly SemaphoreSlim DecodeSlots = new(2);

    internal string DirectoryPath { get; } = DesktopFileSystem.Instance.NormalizeSystemAliases(Path.GetFullPath(directory));

    internal async Task<AttachmentPreview> SaveAsync(AttachmentPreview attachment, CancellationToken token)
    {
        if (attachment.ImageData is null)
        {
            return await SaveCoreAsync(attachment, token).ConfigureAwait(false);
        }

        await DecodeSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => SaveCoreAsync(attachment, token), token).ConfigureAwait(false);
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    internal async Task<byte[]?> ReadAsync(string id, bool thumbnail, CancellationToken token)
    {
        if (!ValidId(id))
        {
            return null;
        }

        try
        {
            var filename = AssetPath(id, thumbnail);
            var limit = thumbnail ? MaximumThumbnailBytes : AttachmentPreview.MaximumImageBytes;
            var bytes = await RegularFileRead.ReadAsync(filename, limit, token).ConfigureAwait(false);
            if (!thumbnail && bytes is not null && !string.Equals(Id(bytes), id, StringComparison.Ordinal))
            {
                return null;
            }

            return bytes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal Task CopyToAsync(ChatImageStore target, CancellationToken token) => Task.Run(async () =>
    {
        if (!Directory.Exists(DirectoryPath))
        {
            return;
        }

        RegularPath.Check(DirectoryPath, directory: true);
        foreach (var file in Directory.EnumerateFiles(DirectoryPath))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(file);
            var extension = Path.GetExtension(file);
            if (!ValidId(name) || extension is not (".image" or ".jpg"))
            {
                continue;
            }

            var thumbnail = extension == ".jpg";
            var bytes = await ReadAsync(name, thumbnail, token).ConfigureAwait(false);
            if (bytes is null)
            {
                throw new IOException("A saved image could not be copied.");
            }

            target.EnsureDirectory();
            var destination = target.AssetPath(name, thumbnail);
            await WriteAsync(destination, bytes, token).ConfigureAwait(false);
        }
    }, token);

    internal async Task<AttachmentPreview?> BindExistingAsync(AttachmentPreview attachment, CancellationToken token)
    {
        if (attachment.ImageData is not { Length: > 0 and <= AttachmentPreview.MaximumImageBytes } bytes)
        {
            return null;
        }

        var id = Id(bytes);
        if (!await IsCompleteAsync(id, token).ConfigureAwait(false))
        {
            return null;
        }

        var size = AttachmentPreview.Dimensions(bytes);
        return size is { } dimensions ? Reference(attachment, id, dimensions) : null;
    }

    internal async Task<bool> IsCompleteAsync(string id, CancellationToken token)
    {
        var original = await ReadAsync(id, false, token).ConfigureAwait(false);
        if (original is null)
        {
            return false;
        }

        var thumbnail = await ReadAsync(id, true, token).ConfigureAwait(false);
        return thumbnail is not null && ValidThumbnail(thumbnail);
    }

    private async Task<AttachmentPreview> SaveCoreAsync(AttachmentPreview attachment, CancellationToken token)
    {
        if (attachment.AssetId is not null)
        {
            return attachment with { Storage = this, ImageData = null, Thumbnail = null };
        }

        if (attachment.ImageData is not { } bytes)
        {
            return attachment;
        }

        token.ThrowIfCancellationRequested();
        try
        {
            var existing = await BindExistingAsync(attachment, token).ConfigureAwait(false);
            if (existing is not null)
            {
                return existing;
            }

            var thumbnail = CreateThumbnail(bytes);
            if (thumbnail is not { } preview)
            {
                return attachment with { ImageData = null, Thumbnail = null, Unavailable = true };
            }

            var id = Id(bytes);
            EnsureDirectory();
            token.ThrowIfCancellationRequested();
            var originalPath = AssetPath(id, false);
            var thumbnailPath = AssetPath(id, true);
            await WriteAsync(originalPath, bytes, token).ConfigureAwait(false);
            await WriteAsync(thumbnailPath, preview.Bytes, token).ConfigureAwait(false);
            return Reference(attachment, id, preview.Size);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return attachment with { ImageData = null, Thumbnail = null, Unavailable = true };
        }
    }

    private AttachmentPreview Reference(AttachmentPreview attachment, string id, Avalonia.PixelSize size) => attachment with
    {
        AssetId = id, PixelWidth = size.Width, PixelHeight = size.Height, Storage = this,
        ImageData = null, Thumbnail = null, Unavailable = false,
    };

    private void EnsureDirectory()
    {
        var parent = Path.GetDirectoryName(DirectoryPath) ?? throw new IOException("Image storage has no parent.");
        RegularPath.Check(parent, directory: true);
        Directory.CreateDirectory(DirectoryPath);
        RegularPath.Check(DirectoryPath, directory: true);
    }

    private string AssetPath(string id, bool thumbnail)
    {
        if (!ValidId(id))
        {
            throw new ArgumentException("Invalid image reference.", nameof(id));
        }

        return Path.Combine(DirectoryPath, id + (thumbnail ? ".jpg" : ".image"));
    }

    private static bool ValidId(string id) => id.Length == 64 && id.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string Id(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static async Task WriteAsync(string path, byte[] bytes, CancellationToken token)
    {
        try
        {
            RegularPath.Check(path, directory: false);
            var existing = await RegularFileRead.ReadAsync(path, bytes.Length, token).ConfigureAwait(false);
            if (existing is not null && existing.AsSpan().SequenceEqual(bytes))
            {
                return;
            }
        }
        catch (FileNotFoundException)
        {
        }

        token.ThrowIfCancellationRequested();
        DesktopFileSystem.Instance.ReplaceFileAtomically(path, bytes);
    }

    private static bool ValidThumbnail(byte[] source)
    {
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg ||
            codec.Info.Width is <= 0 or > ThumbnailSide || codec.Info.Height is <= 0 or > ThumbnailSide)
        {
            return false;
        }

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        return codec.GetPixels(info, bitmap.GetPixels()) == SKCodecResult.Success;
    }

    private static (byte[] Bytes, Avalonia.PixelSize Size)? CreateThumbnail(byte[] source)
    {
        if (source.Length is 0 or > AttachmentPreview.MaximumImageBytes)
        {
            return null;
        }

        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > MaximumPixels)
        {
            return null;
        }

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var decoded = new SKBitmap(info);
        if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        var scale = Math.Min(1d, (double)ThumbnailSide / Math.Max(info.Width, info.Height));
        var scaled = new SKImageInfo(Math.Max(1, (int)(info.Width * scale)), Math.Max(1, (int)(info.Height * scale)));
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);
        using var resized = decoded.Resize(scaled, sampling);
        if (resized is null)
        {
            return null;
        }

        using var image = SKImage.FromBitmap(resized);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 75);
        if (encoded is null || encoded.Size > MaximumThumbnailBytes)
        {
            return null;
        }

        var size = new Avalonia.PixelSize(info.Width, info.Height);
        return (encoded.ToArray(), size);
    }
}
