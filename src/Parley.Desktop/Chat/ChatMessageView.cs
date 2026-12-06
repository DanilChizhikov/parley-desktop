using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Parley.Desktop.Chat;

internal sealed class ChatMessageView : Border
{
    private readonly ChatLine _line;
    private readonly TextBlock _title;
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private int _length = -1;
    private bool _failed;

    internal ChatMessageView(ChatLine line)
    {
        _line = line;
        _title = new TextBlock { Text = line.Title, FontWeight = FontWeight.SemiBold };
        _title.Classes.Add("caption");
        var collapsed = line.Label is "SpeakerThinking" or "SpeakerTool";
        if (collapsed)
        {
            Child = new Expander { Header = _title, Content = _body, HorizontalAlignment = HorizontalAlignment.Stretch };
            Classes.Add("inset");
        }
        else
        {
            Child = new StackPanel { Spacing = 5, Children = { _title, _body } };
        }

        if (line.Label == "SpeakerUser")
        {
            Classes.Add("inset");
            HorizontalAlignment = HorizontalAlignment.Right;
            MaxWidth = 608;
        }
        else if (line.Label is "SpeakerNotice" or "SpeakerError")
        {
            _title.Classes.Add(line.Label == "SpeakerError" ? "danger" : "info");
        }

        Refresh();
    }

    internal void Refresh()
    {
        var length = _line.Content.Length;
        if (length == _length && _failed == _line.Failed)
        {
            return;
        }

        _length = length;
        _failed = _line.Failed;
        _title.Classes.Set("danger", _failed || _line.Label == "SpeakerError");
        var text = _line.Content.ToString();
        _body.Content = _line.Label switch
        {
            "SpeakerParley" or "SpeakerThinking" => ChatMarkdown.Render(text),
            "SpeakerTool" when text.Contains("\n@@ ", StringComparison.Ordinal) => ChatMarkdown.RenderCode(text, true),
            _ => ChatMarkdown.Plain(text)
        };
    }
}
