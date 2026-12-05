using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed partial class CommandPaletteDialog : Window
{
    private readonly CommandPaletteIndex _index;

    internal CommandPaletteDialog(CommandPaletteIndex index, bool projectsOnly)
    {
        _index = index;
        InitializeComponent();
        Title = UiText.Get(projectsOnly ? "SwitchProject" : "CommandPalette");
        SearchField.PlaceholderText = UiText.Get(projectsOnly ? "FindProject" : "FindCommandOrSession");
        AutomationProperties.SetName(SearchField, SearchField.PlaceholderText);
        AutomationProperties.SetName(Results, UiText.Get("PaletteResults"));
        NoResults.Text = UiText.Get("PaletteNoResults");
        OpenButton.Content = UiText.Get("PaletteOpen");
        OpenButton.Click += (_, _) => OpenSelection();
        Results.DoubleTapped += (_, _) => OpenSelection();
        SearchField.TextChanged += (_, _) => RefreshResults();
        Opened += (_, _) => SearchField.Focus();
        AddHandler(KeyDownEvent, HandleKey, RoutingStrategies.Tunnel);
        RefreshResults();
    }

    private void RefreshResults()
    {
        var found = _index.Search(SearchField.Text);
        Results.ItemsSource = found;
        Results.SelectedIndex = found.Length == 0 ? -1 : 0;
        NoResults.IsVisible = found.Length == 0;
        OpenButton.IsEnabled = found.Length > 0;
    }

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
