using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ImagePreviewPresenter : Grid
{
    private static readonly SemaphoreSlim DecodeSlots = new(4);
    private readonly AttachmentPreview _attachment;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _unavailable;
    private CancellationTokenSource? _operation;
    private Bitmap? _bitmap;
    private bool _failed;

    internal ImagePreviewPresenter(AttachmentPreview attachment)
    {
        _attachment = attachment;
        Width = 158;
        Height = 112;
        _unavailable = Typography.Text(UiText.Get("ImageUnavailable"), "muted small");
        _unavailable.IsVisible = false;
        _unavailable.TextWrapping = TextWrapping.Wrap;
        _unavailable.HorizontalAlignment = HorizontalAlignment.Center;
        _unavailable.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_image);
        Children.Add(_unavailable);
        EffectiveViewportChanged += OnViewportChanged;
        DetachedFromVisualTree += (_, _) => Unload();
    }

    private async void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs args)
    {
        var bounds = new Rect(Bounds.Size);
        var viewport = args.EffectiveViewport;
        if (bounds.Width <= 0 || bounds.Height <= 0 || !bounds.Intersects(viewport))
        {
            Unload();
            return;
        }

        if (_bitmap is not null || _operation is not null || _failed)
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        Bitmap? decoded = null;
        try
        {
            await DecodeSlots.WaitAsync(operation.Token);
            try
            {
                var token = operation.Token;
                decoded = await Task.Run(() => DecodeAsync(token), token);
            }
            finally
            {
                DecodeSlots.Release();
            }

            if (!ReferenceEquals(_operation, operation) || operation.IsCancellationRequested)
            {
                return;
            }

            if (decoded is null)
            {
                Fail();
                return;
            }

            _bitmap = decoded;
            decoded = null;
            _image.Source = _bitmap;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            if (ReferenceEquals(_operation, operation))
            {
                Fail();
            }
        }
        finally
        {
            decoded?.Dispose();
            if (ReferenceEquals(_operation, operation))
            {
                _operation = null;
            }
        }
    }

    private async Task<Bitmap?> DecodeAsync(CancellationToken token)
    {
        var bytes = await _attachment.LoadThumbnailAsync(token).ConfigureAwait(false);
        var size = AttachmentPreview.Dimensions(bytes);
        if (bytes is null || size is not { } dimensions)
        {
            return null;
        }

        token.ThrowIfCancellationRequested();
        using var input = new MemoryStream(bytes, writable: false);
        var result = dimensions.Width >= dimensions.Height
            ? Bitmap.DecodeToWidth(input, Math.Min(320, dimensions.Width), BitmapInterpolationMode.MediumQuality)
            : Bitmap.DecodeToHeight(input, Math.Min(320, dimensions.Height), BitmapInterpolationMode.MediumQuality);
        return result;
    }

    private void Fail()
    {
        _failed = true;
        _image.IsVisible = false;
        _unavailable.IsVisible = true;
    }

    private void Unload()
    {
        var operation = _operation;
        _operation = null;
        operation?.Cancel();
        _image.Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
