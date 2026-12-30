using Avalonia.Controls;
using Parley.Desktop.Chat.Blocks;

namespace Parley.Desktop.Chat;

internal sealed class ChatMessageView : Border
{
    private readonly ITranscriptBlock _block;
    private readonly Control _content;
    private WorkedForBlock? _group;

    internal ChatMessageView(ChatLine line, TranscriptContext context)
    {
        Control block = line switch
        {
            { Tool: not null } => new ToolCard(line, context),
            { Label: "SpeakerImages" } => new ImageGalleryBlock(line),
            { Label: "SpeakerThinking" } => new ThinkingBlock(line),
            { Label: "SpeakerNotice" or "SpeakerError" } => new NoticeBlock(line, context),
            _ => new MessageBlock(line, context),
        };
        _block = (ITranscriptBlock)block;
        _content = block;
        Classes.Set("chat-reasoning", line.Label == "SpeakerThinking");
        IsVisible = !line.PanelOnly;
        Child = block;
    }

    internal void Refresh() => _block.Refresh();

    internal void ShowGroup(IReadOnlyList<ChatLine> lines, (int Start, int End) range, string? root)
    {
        _group ??= new WorkedForBlock(root);
        _group.Show(lines, range.Start, range.End);
        Child = _group;
    }

    internal void ShowSingle() => Child = _content;

    internal static void GroupRows(Controls rows, IReadOnlyList<ChatLine> lines, (bool Enabled, int Start, string? Root) view)
    {
        var start = Math.Clamp(view.Start, 0, rows.Count);
        while (start > 0 && start < lines.Count && lines[start - 1].TurnId == lines[start].TurnId &&
            Presentation.TranscriptGrouping.CanGroup(lines[start - 1]))
        {
            start--;
        }
        for (var index = start; index < rows.Count;)
        {
            var row = (ChatMessageView)rows[index];
            row.IsVisible = !lines[index].PanelOnly;
            if (!view.Enabled || !Presentation.TranscriptGrouping.CanGroup(lines[index]))
            {
                row.ShowSingle();
                index++;
                continue;
            }

            var end = Presentation.TranscriptGrouping.End(lines, index, rows.Count);
            row.ShowGroup(lines, (index, end), view.Root);
            for (var hidden = index + 1; hidden < end; hidden++)
            {
                rows[hidden].IsVisible = false;
            }
            index = end;
        }
    }
}
