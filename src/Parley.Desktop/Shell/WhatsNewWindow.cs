using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class WhatsNewWindow : Window
{
    internal WhatsNewWindow((string Version, string Notes) release, Action restart)
    {
        Title = UiText.Format("ReleaseNotes", release.Version);
        Width = 680;
        Height = 600;
        MinWidth = 420;
        MinHeight = 360;
        Classes.Add("dialog");
        var icon = new LineIcon { Data = IconGeometry.Gift, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
        icon.Classes.Add("success");
        var heading = Typography.Text(UiText.Format("ReleaseNotes", release.Version), "heading");
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { icon, heading } };
        var notes = ChatMarkdown.Render(release.Notes);
        var scroller = new ScrollViewer { Content = notes, Padding = new Thickness(0, 0, 12, 0) };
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
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 16, Margin = new Thickness(24) };
        Grid.SetRow(scroller, 1);
        Grid.SetRow(actions, 2);
        layout.Children.Add(header);
        layout.Children.Add(scroller);
        layout.Children.Add(actions);
        Content = layout;
    }
}
