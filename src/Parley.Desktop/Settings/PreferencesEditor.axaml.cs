using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Styling;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class PreferencesEditor : UserControl
{
    private DesktopTheme _theme;

    internal event Action<WorkspacePreferences>? Saved;

    internal PreferencesEditor(WorkspacePreferences preferences, bool appearance)
    {
        InitializeComponent();
        Themes.IsVisible = appearance;
        ProjectOptions.IsVisible = !appearance;
        ThemeLabel.Text = UiText.Get("Theme");
        var shownTheme = preferences.Theme switch
        {
            DesktopTheme.Light or DesktopTheme.Dark or DesktopTheme.Dracula => preferences.Theme,
            _ => Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? DesktopTheme.Dark : DesktopTheme.Light,
        };
        _theme = preferences.Theme;
        SystemOption.Content = UiText.Get("SystemTheme");
        SystemOption.IsChecked = _theme is DesktopTheme.None or DesktopTheme.System;
        SystemOption.Click += (_, _) => _theme = DesktopTheme.System;
        LightOption.IsChecked = _theme == DesktopTheme.Light;
        DarkOption.IsChecked = _theme == DesktopTheme.Dark;
        DraculaOption.IsChecked = shownTheme == DesktopTheme.Dracula;
        RegisterThemeOption(LightOption, LightLabel, DesktopTheme.Light);
        RegisterThemeOption(DarkOption, DarkLabel, DesktopTheme.Dark);
        RegisterThemeOption(DraculaOption, DraculaLabel, DesktopTheme.Dracula);
        WorktreesOption.Content = UiText.Get("CreateWorktrees");
        WorktreesOption.IsChecked = preferences.UseWorktrees;
        AutoMergeOption.Content = UiText.Get("AutoMergePreference");
        AutoMergeOption.IsChecked = preferences.AutoMerge;
        SaveButton.Content = UiText.Get("Save");
        SaveButton.Click += (_, _) => Saved?.Invoke(preferences with
        {
            Theme = _theme,
            UseWorktrees = WorktreesOption.IsChecked == true,
            AutoMerge = AutoMergeOption.IsChecked == true
        });
    }

    private void RegisterThemeOption(RadioButton option, TextBlock label, DesktopTheme theme)
    {
        label.Text = UiText.Get("Theme" + theme);
        AutomationProperties.SetName(option, label.Text);
        option.Click += (_, _) => _theme = theme;
        option.IsCheckedChanged += (_, _) =>
        {
            if (option.IsChecked == true)
            {
                _theme = theme;
            }
        };
    }
}
