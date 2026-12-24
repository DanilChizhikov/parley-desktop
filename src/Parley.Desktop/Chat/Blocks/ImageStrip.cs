using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class ImageStrip
{
    internal static Control CreateCard(AttachmentPreview attachment)
    {
        var name = Typography.Text(attachment.Name, "caption");
        name.FontFamily = Typography.Mono;
        name.MaxWidth = 158;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var details = new StackPanel { Spacing = 2, Children = { name } };
        if (!string.IsNullOrWhiteSpace(attachment.Origin))
        {
            var origin = Typography.Text(attachment.Origin, "muted small");
            origin.TextTrimming = TextTrimming.CharacterEllipsis;
            origin.MaxWidth = 158;
            details.Children.Add(origin);
        }

        var dimensions = attachment.DisplaySize;
        if (attachment.Unavailable || dimensions is not { } size)
        {
            var missing = Typography.Text(UiText.Get("ImageUnavailable"), "muted small");
            missing.TextWrapping = TextWrapping.Wrap;
            missing.MaxWidth = 158;
            details.Children.Add(missing);
            var unavailable = new Border { Child = details, Width = 178, Padding = new Thickness(8) };
            unavailable.Classes.Add("attachment-card");
            return unavailable;
        }

        var preview = new ImagePreviewPresenter(attachment);
        var metadata = UiText.Format("ChatImageDimensions", size.Width, size.Height);
        if (!attachment.HasOriginal)
        {
            metadata += " · " + UiText.Get("ChatImagePreviewOnly");
        }

        var caption = Typography.Text(metadata, "muted small");
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.MaxWidth = 158;
        details.Children.Add(caption);
        var content = new StackPanel { Spacing = 6, Children = { preview, details } };
        var button = new Button
        {
            Content = content, Width = 178, Padding = new Thickness(8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        button.Classes.Add("chat-image-card");
        var description = UiText.Format("ChatOpenImage", attachment.Name);
        AutomationProperties.SetName(button, description);
        ToolTip.SetTip(button, description);
        button.Click += async (_, _) =>
        {
            if (button.IsEnabled && TopLevel.GetTopLevel(button) is Window owner)
            {
                button.IsEnabled = false;
                try
                {
                    await ImageViewerDialog.ShowAsync(owner, attachment);
                }
                finally
                {
                    button.IsEnabled = true;
                }
            }
        };
        return button;
    }
}
