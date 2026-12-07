using Avalonia.Controls;
using Parley.Desktop.Chat.Blocks;

namespace Parley.Desktop.Chat;

internal sealed class ChatMessageView : Border
{
    private readonly ITranscriptBlock _block;

    internal ChatMessageView(ChatLine line, TranscriptContext context)
    {
        Control block = line switch
        {
            { Tool: not null } => new ToolCard(line, context),
            { Label: "SpeakerThinking" } => new ThinkingBlock(line),
            { Label: "SpeakerNotice" or "SpeakerError" } => new NoticeBlock(line, context),
            _ => new MessageBlock(line, context),
        };
        _block = (ITranscriptBlock)block;
        Classes.Set("chat-reasoning", line.Label == "SpeakerThinking");
        Child = block;
    }

    internal void Refresh() => _block.Refresh();
}
