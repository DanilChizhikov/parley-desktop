using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Appearance;

internal sealed class ProviderBadge : Border
{
    private readonly LineIcon _glyph = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        UseLayoutRounding = false,
        Width = 11, Height = 11, StrokeWidth = 2,
    };

    internal ProviderBadge(BackendKind kind, bool small = false)
    {
        Width = Height = small ? 14 : 16;
        CornerRadius = new CornerRadius(4);
        VerticalAlignment = VerticalAlignment.Center;
        Child = _glyph;
        Show(kind);
    }

    internal void Show(BackendKind kind)
    {
        IsVisible = kind != BackendKind.None;
        Classes.Set("provider-claude", kind == BackendKind.Claude);
        Classes.Set("provider-codex", kind == BackendKind.Codex);
        Classes.Set("provider-local", kind == BackendKind.OpenAi);
        _glyph.Data = kind switch
        {
            BackendKind.Claude => IconGeometry.ProviderClaude,
            BackendKind.Codex => IconGeometry.ProviderCodex,
            _ => IconGeometry.ProviderLocal,
        };
    }
}
