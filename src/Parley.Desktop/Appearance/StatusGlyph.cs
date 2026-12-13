using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Appearance;

internal sealed class StatusGlyph : Panel
{
    private readonly Border _dot = new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3) };
    private readonly LoadingSpinner _spinner = new() { Width = 12, Height = 12, IsVisible = false };

    internal StatusGlyph()
    {
        Width = Height = 12;
        VerticalAlignment = VerticalAlignment.Center;
        _dot.Classes.Add("status-dot");
        _dot.HorizontalAlignment = HorizontalAlignment.Center;
        _dot.VerticalAlignment = VerticalAlignment.Center;
        _spinner.Classes.Add("status-running");
        Children.Add(_dot);
        Children.Add(_spinner);
    }

    internal void Show(ProjectStatus status, bool unread = false, bool done = false)
    {
        var running = status == ProjectStatus.Running;
        var attention = NeedsAttention(status) && status != ProjectStatus.Error;
        _spinner.IsVisible = running;
        _dot.IsVisible = !running;
        _dot.Classes.Set("warning", attention);
        _dot.Classes.Set("attention-halo", attention);
        _dot.Classes.Set("danger", status == ProjectStatus.Error);
        _dot.Classes.Set("unread", unread && status == ProjectStatus.Idle);
        _dot.Classes.Set("done", done && !unread && status == ProjectStatus.Idle);
        ToolTip.SetTip(this, UiText.Get(status == ProjectStatus.Idle && unread ? "UnreadReply" :
            status == ProjectStatus.Idle && done ? "ToolStatusDone" : "Status" + status));
    }

    internal static bool NeedsAttention(ProjectStatus status) =>
        status is ProjectStatus.NeedsInput or ProjectStatus.Stalled or ProjectStatus.RateLimited or ProjectStatus.Error;
}
