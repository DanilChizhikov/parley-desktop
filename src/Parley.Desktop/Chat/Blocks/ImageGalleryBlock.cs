using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class ImageGalleryBlock : Border, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly WrapPanel _gallery = new() { ItemSpacing = 8, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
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

        _count.Text = images.Count == 1 ? UiText.Get("ChatSingleImage") : UiText.Format("ChatImageCount", images.Count);
        for (var index = 0; index < images.Count; index++)
        {
            if (index < _gallery.Children.Count && _shown is not null && index < _shown.Count && Equals(_shown[index], images[index]))
            {
                continue;
            }

            var card = ImageStrip.CreateCard(images[index]);
            if (index < _gallery.Children.Count)
            {
                _gallery.Children[index] = card;
            }
            else
            {
                _gallery.Children.Add(card);
            }
        }

        while (_gallery.Children.Count > images.Count)
        {
            _gallery.Children.RemoveAt(_gallery.Children.Count - 1);
        }
        _shown = images;
    }
}
