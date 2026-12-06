using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed class ChatMessageView : Border
{
    private readonly ChatLine _line;
    private readonly TextBlock _title;
    private readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private int _length = -1;
    private bool _failed;
    private ApprovalOutcome? _decision;

    internal ChatMessageView(ChatLine line, Action<ChatLine>? handoff = null)
    {
        _line = line;
        _title = new TextBlock { Text = line.Title, FontWeight = FontWeight.SemiBold };
        _title.Classes.Add("caption");
        Classes.Set("chat-reasoning", line.Label == "SpeakerThinking");
        var collapsed = line.Label is "SpeakerThinking" or "SpeakerTool";
        if (collapsed)
        {
            var activity = new Expander { Header = _title, Content = _body, HorizontalAlignment = HorizontalAlignment.Stretch };
            activity.Classes.Add("chat-activity");
            Child = activity;
        }
        else
        {
            Child = new StackPanel { Spacing = 5, Children = { _title, _body } };
        }

        if (line.Label is "SpeakerUser" or "SpeakerParley")
        {
            var copy = new MenuItem { Header = UiText.Get("CopyMessage") };
            copy.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(line.Content.ToString());
                }
            };
            ContextMenu = new ContextMenu { Items = { copy } };
            if (handoff is not null)
            {
                var transfer = new MenuItem { Header = UiText.Get("SendContextThroughMessage") };
                transfer.Click += (_, _) => handoff(line);
                ContextMenu.Items.Add(transfer);
            }
        }

        if (line.Label == "SpeakerUser")
        {
            Classes.Add("chat-user");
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
        if (length == _length && _failed == _line.Failed && _decision == _line.Decision)
        {
            return;
        }

        _length = length;
        _failed = _line.Failed;
        _decision = _line.Decision;
        _title.Text = _decision is { } outcome ? $"{_line.Title} · {UiText.Get("ApprovalOutcome" + outcome)}" : _line.Title;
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
