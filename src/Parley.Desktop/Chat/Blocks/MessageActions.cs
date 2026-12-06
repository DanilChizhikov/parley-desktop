using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Blocks;

internal static class MessageActions
{
    internal static StackPanel Create(ChatLine line, TranscriptContext context, HorizontalAlignment alignment)
    {
        var copy = CodeBlockView.CopyButton(() => line.Content.ToString());
        LineIcon.Label(copy, UiText.Get("CopyMessage"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = alignment, Children = { copy } };
        actions.Classes.Add("message-actions");
        if (context.Handoff is { } handoff && line.Label == "SpeakerParley")
        {
            var fork = LineIcon.CompactButton(IconGeometry.GitFork, UiText.Get("ForkThroughMessage"));
            fork.Height = 24;
            fork.Width = 26;
            fork.Click += (_, _) => handoff(line);
            actions.Children.Add(fork);
        }

        return actions;
    }

    internal static ContextMenu Menu(ChatLine line, TranscriptContext context, Control owner)
    {
        var copy = new MenuItem { Header = UiText.Get("CopyMessage") };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(line.Content.ToString());
            }
        };
        var menu = new ContextMenu { Items = { copy } };
        if (context.Handoff is { } handoff)
        {
            var transfer = new MenuItem { Header = UiText.Get("SendContextThroughMessage") };
            transfer.Click += (_, _) => handoff(line);
            menu.Items.Add(transfer);
        }

        return menu;
    }
}
