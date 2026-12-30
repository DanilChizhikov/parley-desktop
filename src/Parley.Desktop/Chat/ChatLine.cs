using System.Text;
using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed class ChatLine(string label)
{
    internal string Label { get; } = label;
    internal StringBuilder Content { get; } = new();
    internal string? Heading { get; set; }
    internal Guid TurnId { get; init; }
    internal bool PanelOnly { get; set; }
    internal bool Failed { get; set; }
    internal ApprovalOutcome? Decision { get; set; }
    internal IReadOnlyList<AttachmentPreview> Attachments { get; set; } = [];
    internal ChatToolCall? Tool { get; init; }
    internal string? Code { get; init; }
    internal DateTimeOffset? StartedAt { get; set; }
    internal DateTimeOffset? FinishedAt { get; set; }
    internal bool IsLive => StartedAt is not null && FinishedAt is null;
    internal string Title => Heading ?? UiText.Get(Label);
}
