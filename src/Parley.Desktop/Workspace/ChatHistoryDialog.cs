using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Workspace;

internal sealed class ChatHistoryDialog : DialogView<(string Root, Guid? Session, bool Delete)?>
{
    private readonly IReadOnlyList<WorkspaceProject> _projects;
    private readonly TextBox _search = new();
    private readonly ListBox _results = new();
    private readonly Button _open = new();
    private readonly Button _reveal;
    private readonly Button _delete = new();

    internal ChatHistoryDialog(IReadOnlyList<WorkspaceProject> projects)
    {
        _projects = projects;
        Placement = DialogPlacement.Top;
        Title = UiText.Get("ChatHistory");
        var filter = UiText.Get("FindChat");
        _search.PlaceholderText = filter;
        AutomationProperties.SetName(_search, filter);
        AutomationProperties.SetName(_results, Title);
        var revealLabel = UiText.Get("RevealHistory");
        _reveal = LineIcon.Button(IconGeometry.FolderOpen, revealLabel);
        _reveal.Click += (_, _) =>
        {
            if (_results.SelectedItem is ListBoxItem { Tag: HistoryEntry entry })
            {
                Close((entry.Project.Root, null, false));
            }
        };
        _open.Content = UiText.Get("PaletteOpen");
        _open.Classes.Add("primary");
        _open.Click += (_, _) => Resolve(false);
        _delete.Content = UiText.Get("DeleteChat");
        Appearance.LineIcon.Label(_delete, UiText.Get("DeleteChat"));
        _delete.Classes.Add("quiet");
        _delete.Classes.Add("danger");
        _delete.Click += (_, _) => Resolve(true);
        var empty = new TextBlock { Text = UiText.Get("PaletteNoResults"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        empty.Classes.Add("muted");
        var results = new Panel { Children = { _results, empty } };
        _results.MaxHeight = 340;
        _results.MinHeight = 96;
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
            Children = { _reveal, _delete, _open } };
        _reveal.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(_delete, 1);
        Grid.SetColumn(_open, 2);
        var body = new StackPanel { Spacing = 12, Children = { _search, results } };
        var hint = UiText.Get("HistorySubtitle");
        SetLayout(body, actions, (IconGeometry.History, hint, "muted"));
        _results.SelectionChanged += (_, _) => _reveal.IsEnabled = _open.IsEnabled = _delete.IsEnabled = _results.SelectedItem is ListBoxItem;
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
        var matches = HistoryEntry.Search(_projects, _search.Text);
        for (var index = 0; index < matches.Length; index++)
        {
            var entry = matches[index];
            var title = new TextBlock { Text = entry.Title, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            var description = new TextBlock { Text = entry.Detail, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            description.Classes.Add("small");
            description.Classes.Add("muted");
            var row = new StackPanel { Spacing = 2, Children = { title, description } };
            var badge = new ProviderBadge(entry.Session.Profile.Kind, small: true);
            Grid.SetColumn(row, 1);
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { badge, row } };
            var item = new ListBoxItem { Content = content, Tag = entry };
            _results.Items.Add(item);
        }

        _results.SelectedIndex = _results.ItemCount == 0 ? -1 : 0;
        _reveal.IsEnabled = _open.IsEnabled = _delete.IsEnabled = _results.SelectedIndex >= 0;
    }

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        switch (args.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Enter when _search.IsFocused || _results.IsKeyboardFocusWithin:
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
        if (_results.SelectedItem is ListBoxItem { Tag: HistoryEntry entry })
        {
            Close((entry.Project.Root, entry.Session.Id, delete));
        }
    }
}
