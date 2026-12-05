using Avalonia.Automation;
using Avalonia.Controls;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class PreferencesDialog : Window
{
    internal PreferencesDialog(WorkspacePreferences preferences)
    {
        InitializeComponent();
        Title = UiText.Get("Preferences");
        ThemeLabel.Text = UiText.Get("Theme");
        AutomationProperties.SetName(ThemePicker, ThemeLabel.Text);
        string[] themes = [UiText.Get("ThemeSystem"), UiText.Get("ThemeDracula")];
        ThemePicker.ItemsSource = themes;
        ThemePicker.SelectedIndex = preferences.Theme == DesktopTheme.Dracula ? 1 : 0;
        WorktreesOption.Content = UiText.Get("CreateWorktrees");
        WorktreesOption.IsChecked = preferences.UseWorktrees;
        AutoMergeOption.Content = UiText.Get("AutoMergePreference");
        AutoMergeOption.IsChecked = preferences.AutoMerge;
        SaveButton.Content = UiText.Get("Save");
        CancelButton.Content = UiText.Get("CancelAction");
        CancelButton.Click += (_, _) => Close();
        SaveButton.Click += (_, _) => Close(preferences with
        {
            Theme = ThemePicker.SelectedIndex == 1 ? DesktopTheme.Dracula : DesktopTheme.System,
            UseWorktrees = WorktreesOption.IsChecked == true,
            AutoMerge = AutoMergeOption.IsChecked == true
        });
    }
}
