using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ImageViewerDialog : DialogView<bool>
{
    private readonly Bitmap _bitmap;
    private readonly Image _image;
    private readonly ScrollViewer _stage;
    private readonly Button _fit;
    private readonly Button _actual;

    private ImageViewerDialog(AttachmentPreview attachment, Bitmap bitmap)
    {
        _bitmap = bitmap;
        Title = attachment.Name;
        MaxWidth = 900;
        MaxHeight = 690;
        _image = new Image { Source = bitmap, Stretch = Stretch.Uniform };
        _stage = new ScrollViewer { Content = _image, MaxHeight = 460, Height = 460 };
        _stage.Classes.Add("image-viewer-stage");
        _fit = new Button { Content = UiText.Get("ChatImageFit") };
        _actual = new Button { Content = UiText.Get("ChatImageActualSize") };
        _fit.Click += (_, _) => SetZoom(false);
        _actual.Click += (_, _) => SetZoom(true);
        var close = new Button { Content = UiText.Get("CloseDialog"), IsCancel = true };
        close.Classes.Add("quiet");
        close.Click += (_, _) => Close();
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6 };
        Grid.SetColumn(_actual, 1);
        Grid.SetColumn(close, 3);
        footer.Children.Add(_fit);
        footer.Children.Add(_actual);
        footer.Children.Add(close);
        var description = UiText.Format("ChatImageDimensions", bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        if (attachment.ImageData is null)
        {
            description += " · " + UiText.Get("ChatImagePreviewOnly");
        }

        SetLayout(_stage, footer, (IconGeometry.Image, description, "muted"));
        SetZoom(false);
        Closed += (_, _) =>
        {
            _image.Source = null;
            _bitmap.Dispose();
        };
    }

    internal static async Task ShowAsync(Window owner, AttachmentPreview attachment)
    {
        var bytes = attachment.ViewData;
        if (AttachmentPreview.Dimensions(bytes) is null || bytes is null)
        {
            return;
        }

        Bitmap bitmap;
        try
        {
            using var source = new MemoryStream(bytes, writable: false);
            bitmap = new Bitmap(source);
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException or NotSupportedException)
        {
            return;
        }

        var dialog = new ImageViewerDialog(attachment, bitmap);
        await dialog.ShowDialog(owner);
    }

    private void SetZoom(bool actual)
    {
        _fit.Classes.Set("primary", !actual);
        _actual.Classes.Set("primary", actual);
        _stage.HorizontalScrollBarVisibility = actual ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _stage.VerticalScrollBarVisibility = actual ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _image.Width = actual ? _bitmap.PixelSize.Width : double.NaN;
        _image.Height = actual ? _bitmap.PixelSize.Height : double.NaN;
        _image.MaxWidth = actual ? double.PositiveInfinity : 820;
        _image.MaxHeight = actual ? double.PositiveInfinity : 460;
        _image.HorizontalAlignment = actual ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _image.VerticalAlignment = actual ? VerticalAlignment.Top : VerticalAlignment.Center;
        _stage.Offset = default;
    }
}
