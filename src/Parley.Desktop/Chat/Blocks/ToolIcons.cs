using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat.Blocks;

internal static class ToolIcons
{
    internal static Geometry For(ToolKind kind) => kind switch
    {
        ToolKind.Shell => IconGeometry.Terminal,
        ToolKind.Read => IconGeometry.FileText,
        ToolKind.Write => IconGeometry.FilePlus,
        ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Patch => IconGeometry.FilePen,
        ToolKind.Search => IconGeometry.Search,
        ToolKind.WebFetch or ToolKind.WebSearch => IconGeometry.Globe,
        ToolKind.Agent or ToolKind.Delegate => IconGeometry.Bot,
        ToolKind.Todo => IconGeometry.ListTodo,
        ToolKind.Question => IconGeometry.MessageSquareText,
        ToolKind.PlanExit or ToolKind.PlanEnter => IconGeometry.Map,
        ToolKind.Skill => IconGeometry.Sparkles,
        ToolKind.Image => IconGeometry.Image,
        ToolKind.Mcp => IconGeometry.Plug,
        _ => IconGeometry.Wrench,
    };
}
