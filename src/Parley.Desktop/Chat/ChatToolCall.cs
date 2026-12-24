using System.Text;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat;

internal sealed class ChatToolCall(string id, string name)
{
    internal string Id { get; } = id;
    internal string Name { get; } = name;
    internal StringBuilder Arguments { get; } = new();
    internal List<ChatLine> Children { get; } = [];
    internal string? Result { get; set; }
    internal bool GalleryImages { get; set; }
    internal ToolRunStatus Status { get; set; } = ToolRunStatus.Running;
    internal string? ParentId { get; set; }
    internal int Revision { get; set; }
}
