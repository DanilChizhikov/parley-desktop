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
    internal bool Failed { get; set; }
    internal ApprovalOutcome? Decision { get; set; }
    internal IReadOnlyList<AttachmentPreview> Attachments { get; set; } = [];
    internal string Title => Heading ?? UiText.Get(Label);
}
