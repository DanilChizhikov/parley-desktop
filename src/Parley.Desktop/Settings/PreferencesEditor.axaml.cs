using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Styling;
using Parley.Core;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class PreferencesEditor : UserControl
{
    private static readonly PermissionMode[] DefaultModes = [PermissionMode.Manual, PermissionMode.AcceptEdits, PermissionMode.Plan, PermissionMode.DontAsk];

    private DesktopTheme _theme;

    internal event Action<WorkspacePreferences, string?>? Saved;

    internal PreferencesEditor(WorkspacePreferences preferences, bool appearance, string? instructions)
    {
        InitializeComponent();
        Themes.IsVisible = appearance;
        ProjectOptions.IsVisible = !appearance;
        InstructionsPanel.IsVisible = !appearance && instructions is not null;
        InstructionsLabel.Text = UiText.Get("ProjectInstructions");
        ProjectInstructions.PlaceholderText = UiText.Get("ProjectInstructionsPlaceholder");
        AutomationProperties.SetName(ProjectInstructions, InstructionsLabel.Text);
        ProjectInstructions.Text = instructions;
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
        ShowReasoningOption.Content = UiText.Get("ShowReasoning");
        ShowReasoningOption.IsChecked = preferences.ShowReasoning;
        OpenSignInLinksOption.Content = UiText.Get("OpenSignInLinks");
        OpenSignInLinksOption.IsChecked = preferences.OpenSignInLinks;
        BehaviorLabel.Text = UiText.Get("BehaviorHeading");
        ProjectBehaviorLabel.Text = UiText.Get("ProjectBehaviorHeading");
        InstructionsHint.Text = UiText.Get("ProjectInstructionsHint");
        MaxHopsLabel.Text = UiText.Get("MaxHops");
        MaxHopsHint.Text = UiText.Get("MaxHopsHint");
        MaxHopsInput.Value = Math.Clamp(preferences.MaxDelegationHops, 1, 12);
        AutomationProperties.SetName(MaxHopsInput, MaxHopsLabel.Text);
        var permissionLabel = UiText.Get("DefaultPermission");
        DefaultPermissionLabel.Text = permissionLabel;
        AutomationProperties.SetName(DefaultPermissionPicker, permissionLabel);
        DefaultPermissionPicker.ItemsSource = DefaultModes.Select(mode => UiText.Get("Mode" + mode)).ToArray();
        DefaultPermissionPicker.SelectedIndex = Math.Max(0, Array.IndexOf(DefaultModes, preferences.DefaultPermission));
        SaveButton.Content = UiText.Get("Save");
        SaveButton.Click += (_, _) => Saved?.Invoke(preferences with
        {
            Theme = _theme,
            ShowReasoning = ShowReasoningOption.IsChecked == true,
            DefaultPermission = DefaultModes[Math.Max(0, DefaultPermissionPicker.SelectedIndex)],
            UseWorktrees = WorktreesOption.IsChecked == true,
            AutoMerge = AutoMergeOption.IsChecked == true,
            OpenSignInLinks = OpenSignInLinksOption.IsChecked == true,
            MaxDelegationHops = (int)(MaxHopsInput.Value ?? 4)
        }, InstructionsPanel.IsVisible ? ProjectInstructions.Text?.Trim() : null);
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
