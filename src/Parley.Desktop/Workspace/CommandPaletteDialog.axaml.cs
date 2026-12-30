using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parley.Desktop.Properties;

using Parley.Desktop.Shell;

namespace Parley.Desktop.Workspace;

internal sealed partial class CommandPaletteDialog : DialogView<CommandPaletteItem?>
{
    private readonly CommandPaletteIndex _index;
    private readonly Dictionary<string, Button> _filters = [];
    private string _filter;

    internal CommandPaletteDialog(CommandPaletteIndex index, bool projectsOnly)
    {
        _index = index;
        _filter = projectsOnly ? "Projects" : "AllFilter";
        InitializeComponent();
        MaxWidth = 660;
        Placement = DialogPlacement.Palette;
        Title = UiText.Get(projectsOnly ? "SwitchProject" : "CommandPalette");
        SearchField.PlaceholderText = UiText.Get(projectsOnly ? "FindProject" : "FindCommandOrSession");
        AutomationProperties.SetName(SearchField, SearchField.PlaceholderText);
        AutomationProperties.SetName(Results, UiText.Get("PaletteResults"));
        NoResults.Text = UiText.Get("PaletteNoResults");
        OpenButton.Content = UiText.Get("PaletteOpen");
        NavigationHint.Text = UiText.Get("PaletteNavigationHint");
        foreach (var resource in new[] { "AllFilter", "Chats", "Projects", "Commands" })
        {
            var filter = new Button { Content = UiText.Get(resource) };
            filter.Classes.AddRange(["quiet", "compact", "graph-switch"]);
            filter.Click += (_, _) =>
            {
                _filter = resource;
                SearchField.PlaceholderText = UiText.Get(resource == "Projects" ? "FindProject" : "FindCommandOrSession");
                RefreshResults();
                SearchField.Focus();
            };
            _filters.Add(resource, filter);
            Filters.Children.Add(filter);
        }
        OpenButton.Click += (_, _) => OpenSelection();
        Results.DoubleTapped += (_, _) => OpenSelection();
        SearchField.TextChanged += (_, _) => RefreshResults();
        Opened += (_, _) => SearchField.Focus();
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
        RefreshResults();
    }

    private void RefreshResults()
    {
        var found = _index.Search(SearchField.Text).GroupBy(Category)
            .Where(group => _filter == "AllFilter" || group.Key == _filter)
            .SelectMany(group => group.Select((item, index) => item with
            {
                Group = index == 0 ? UiText.Get(group.Key).ToUpperInvariant() : null
            })).ToArray();
        foreach (var (name, filter) in _filters)
        {
            filter.Classes.Set("selected", name == _filter);
        }
        Results.ItemsSource = found;
        Results.SelectedIndex = found.Length == 0 ? -1 : 0;
        NoResults.IsVisible = found.Length == 0;
        OpenButton.IsEnabled = found.Length > 0;
    }

    private static string Category(CommandPaletteItem item) => item.Session is not null || item.DotConversation is not null ? "Chats" :
        item.Project is not null ? "Projects" : "Commands";

    private void HandleKey(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            Close();
        }
        else if (args.Key == Key.Enter)
        {
            OpenSelection();
        }
        else if (args.Key is Key.Up or Key.Down && Results.ItemCount > 0)
        {
            var step = args.Key == Key.Up ? -1 : 1;
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + step, 0, Results.ItemCount - 1);
            Results.ScrollIntoView(Results.SelectedIndex);
        }
        else
        {
            return;
        }

        args.Handled = true;
    }

    private void OpenSelection()
    {
        if (Results.SelectedItem is CommandPaletteItem selected)
        {
            Close(selected);
        }
    }
}
