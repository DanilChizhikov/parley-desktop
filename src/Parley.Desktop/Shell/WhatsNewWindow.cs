using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class WhatsNewWindow : DialogView<bool>
{
    internal WhatsNewWindow((string Version, string Notes) release, Action restart)
    {
        Title = UiText.Format("ReleaseNotes", release.Version);
        Placement = DialogPlacement.Center;
        var notes = ChatMarkdown.Render(release.Notes);
        var later = new Button { Content = UiText.Get("Later"), IsCancel = true };
        later.Classes.Add("quiet");
        later.Click += (_, _) => Close();
        var update = new Button { Content = UiText.Get("RestartToUpdate"), IsDefault = true };
        update.Classes.Add("primary");
        update.Click += (_, _) =>
        {
            Close();
            restart();
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { later, update } };
        SetLayout(notes, actions, (IconGeometry.Download, null, "success"));
    }
}
