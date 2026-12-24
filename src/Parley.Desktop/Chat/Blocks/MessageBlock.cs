using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class MessageBlock : StackPanel, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly TranscriptContext _context;
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly WrapPanel _attachments = new() { ItemSpacing = 6, LineSpacing = 6, IsVisible = false };
    private readonly StackPanel _actions;
    private readonly bool _user;
    private IReadOnlyList<AttachmentPreview>? _shownAttachments;
    private int _length = -1;

    internal MessageBlock(ChatLine line, TranscriptContext context)
    {
        _line = line;
        _context = context;
        _user = line.Label == "SpeakerUser";
        Spacing = 4;
        var alignment = _user ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _actions = MessageActions.Create(line, context, alignment);
        if (_user)
        {
            var bubble = new Border { Child = _body, HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 600 };
            bubble.Classes.Add("chat-user");
            _attachments.HorizontalAlignment = HorizontalAlignment.Right;
            Children.Add(_attachments);
            Children.Add(bubble);
        }
        else
        {
            Children.Add(_attachments);
            Children.Add(_body);
        }

        Children.Add(_actions);
        Classes.Add("message");
        ContextMenu = MessageActions.Menu(line, context, this);
        Refresh();
    }

    public void Refresh()
    {
        RenderAttachments();
        var length = _line.Content.Length;
        if (length == _length)
        {
            return;
        }

        _length = length;
        var text = _line.Content.ToString();
        _body.Content = _user ? Plain(text) : ChatMarkdown.Render(text, _context.OpenFile);
        _body.IsVisible = length > 0;
        _actions.IsVisible = length > 0;
    }

    private static SelectableTextBlock Plain(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = Typography.BodyLine };

    private void RenderAttachments()
    {
        var items = _line.Attachments;
        if (ReferenceEquals(_shownAttachments, items))
        {
            return;
        }

        _shownAttachments = items;
        _attachments.IsVisible = items.Count > 0;
        _attachments.Children.Clear();
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index] is not { Name.Length: > 0 } attachment)
            {
                continue;
            }

            if (attachment.IsImage)
            {
                var card = ImageStrip.CreateCard(attachment);
                _attachments.Children.Add(card);
                continue;
            }

            var content = new StackPanel { Spacing = 4 };
            var name = new TextBlock { Text = attachment.Name, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
            name.Classes.Add("caption");
            content.Children.Add(name);
            var frame = new Border { Child = content, Padding = new Thickness(6) };
            frame.Classes.Add("attachment-card");
            _attachments.Children.Add(frame);
        }
    }
}
