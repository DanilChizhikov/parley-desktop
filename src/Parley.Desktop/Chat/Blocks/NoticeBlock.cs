using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat.Blocks;

internal sealed class NoticeBlock : Border, ITranscriptBlock
{
    private readonly ChatLine _line;
    private readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
    private readonly NoticeLevel _level;
    private readonly TranscriptContext _context;
    private int _length = -1;

    internal NoticeBlock(ChatLine line, TranscriptContext context)
    {
        _line = line;
        _context = context;
        _level = NoticeLevels.Classify(line.Label, line.Code);
        var icon = new LineIcon
        {
            Data = _level switch
            {
                NoticeLevel.Error => IconGeometry.CircleAlert,
                NoticeLevel.Warning => IconGeometry.TriangleAlert,
                _ => IconGeometry.Info,
            },
            Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0)
        };
        icon.Classes.Add(_level switch { NoticeLevel.Error => "danger", NoticeLevel.Warning => "warning", _ => "info" });
        Grid.SetColumn(_content, 1);
        Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { icon, _content } };
        Classes.Add("notice");
        Classes.Set("warning", _level == NoticeLevel.Warning);
        Classes.Set("danger", _level == NoticeLevel.Error);
        Refresh();
    }

    public void Refresh()
    {
        if (_length == _line.Content.Length)
        {
            return;
        }

        _length = _line.Content.Length;
        var text = _line.Content.ToString();
        _content.Content = _level == NoticeLevel.Error
            ? CodeBlockView.Plain(text, error: true)
            : ChatMarkdown.Render(text, _context.OpenFile);
    }
}
