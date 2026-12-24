using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ImageGalleryBlock : Border, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly ContentControl _gallery = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _count;
    private IReadOnlyList<AttachmentPreview>? _shown;

    internal ImageGalleryBlock(ChatLine line)
    {
        _line = line;
        _count = Typography.Text(string.Empty, "caption");
        var icon = new LineIcon { Data = IconGeometry.Image, Width = 15, Height = 15 };
        icon.Classes.Add("muted");
        var title = Typography.Text(UiText.Get("ChatImages"), "body");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(title, 1);
        Grid.SetColumn(_count, 2);
        header.Children.Add(icon);
        header.Children.Add(title);
        header.Children.Add(_count);
        var content = new StackPanel { Spacing = 10, Margin = new Thickness(12, 10), Children = { header, _gallery } };
        Classes.Add("tool-card");
        Child = content;
        Refresh();
    }

    public void Refresh()
    {
        var images = _line.Attachments;
        if (ReferenceEquals(_shown, images))
        {
            return;
        }

        _shown = images;
        _count.Text = images.Count == 1 ? UiText.Get("ChatSingleImage") : UiText.Format("ChatImageCount", images.Count);
        _gallery.Content = ImageStrip.Create(images);
    }
}
