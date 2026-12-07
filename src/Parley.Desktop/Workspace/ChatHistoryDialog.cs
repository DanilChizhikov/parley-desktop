using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed class ChatHistoryDialog : Window
{
    private readonly IReadOnlyList<SavedSession> _sessions;
    private readonly TextBox _search = new();
    private readonly ListBox _results = new();
    private readonly Button _open = new();
    private readonly Button _delete = new();

    internal ChatHistoryDialog(IReadOnlyList<SavedSession> sessions)
    {
        _sessions = sessions;
        Width = 570;
        Height = 440;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = UiText.Get("ChatHistory");
        Classes.Add("dialog");
        var filter = UiText.Get("FindChat");
        _search.PlaceholderText = filter;
        AutomationProperties.SetName(_search, filter);
        AutomationProperties.SetName(_results, Title);
        var reveal = Appearance.LineIcon.Button(Appearance.IconGeometry.FolderOpen, UiText.Get("RevealHistory"));
        reveal.IsEnabled = sessions.Count > 0;
        reveal.Click += (_, _) => Close(((Guid?)null, false));
        _open.Content = UiText.Get("PaletteOpen");
        _open.Classes.Add("primary");
        _open.Click += (_, _) => Resolve(false);
        _delete.Content = new Appearance.LineIcon { Data = Appearance.IconGeometry.Trash };
        Appearance.LineIcon.Label(_delete, UiText.Get("DeleteChat"));
        _delete.Classes.Add("quiet");
        _delete.Classes.Add("icon");
        _delete.Classes.Add("danger");
        _delete.Click += (_, _) => Resolve(true);
        var empty = new TextBlock { Text = UiText.Get("PaletteNoResults"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        empty.Classes.Add("muted");
        var results = new Panel { Children = { _results, empty } };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { reveal, _delete } };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { tools, _open } };
        Grid.SetColumn(_open, 1);
        Grid.SetRow(results, 1);
        Grid.SetRow(actions, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(20), Children = { _search, results, actions } };
        _results.SelectionChanged += (_, _) => _open.IsEnabled = _delete.IsEnabled = _results.SelectedItem is ListBoxItem;
        _results.DoubleTapped += (_, _) => Resolve(false);
        _search.TextChanged += (_, _) =>
        {
            Refresh();
            empty.IsVisible = _results.ItemCount == 0;
        };
        Opened += (_, _) => _search.Focus();
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
        Refresh();
        empty.IsVisible = _results.ItemCount == 0;
    }

    private void Refresh()
    {
        _results.Items.Clear();
        var query = _search.Text?.Trim();
        for (var index = _sessions.Count - 1; index >= 0; index--)
        {
            var session = _sessions[index];
            var name = CommandPaletteIndex.SessionLabel(session);
            var detail = $"{session.Profile.DisplayName} · {session.CreatedAt.ToLocalTime():g}";
            if (!string.IsNullOrEmpty(query) && !name.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                !detail.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            var title = new TextBlock { Text = name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            var description = new TextBlock { Text = detail };
            description.Classes.Add("small");
            description.Classes.Add("muted");
            var row = new StackPanel { Spacing = 2, Children = { title, description } };
            var item = new ListBoxItem { Content = row, Tag = session.Id };
            _results.Items.Add(item);
        }

        _results.SelectedIndex = _results.ItemCount == 0 ? -1 : 0;
        _open.IsEnabled = _delete.IsEnabled = _results.SelectedIndex >= 0;
    }

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        switch (args.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Enter when !_delete.IsFocused:
                Resolve(false);
                break;
            case Key.Up or Key.Down when _search.IsFocused && _results.ItemCount > 0:
                var direction = args.Key == Key.Up ? -1 : 1;
                _results.SelectedIndex = Math.Clamp(_results.SelectedIndex + direction, 0, _results.ItemCount - 1);
                _results.ScrollIntoView(_results.SelectedIndex);
                break;
            default:
                return;
        }

        args.Handled = true;
    }

    private void Resolve(bool delete)
    {
        if (_results.SelectedItem is ListBoxItem { Tag: Guid id })
        {
            Close(((Guid?)id, delete));
        }
    }
}
