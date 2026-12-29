using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Parley.Desktop.Appearance;
using Parley.Core;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class PreferencesEditor : UserControl
{
    private static readonly PermissionMode[] DefaultModes = [PermissionMode.Manual, PermissionMode.AcceptEdits, PermissionMode.Plan, PermissionMode.DontAsk];
    private static readonly ChatAutoApprovalPolicy[] AutoPolicies = [ChatAutoApprovalPolicy.ExistingRules, ChatAutoApprovalPolicy.AllowAllOrdinary];

    private DesktopTheme _theme;
    private int _depth;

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
        _theme = preferences.Theme;
        SystemLabel.Text = UiText.Get("SystemTheme");
        SystemOption.IsChecked = _theme is DesktopTheme.None or DesktopTheme.System;
        SystemOption.Click += (_, _) => SelectTheme(DesktopTheme.System);
        LightOption.IsChecked = _theme == DesktopTheme.Light;
        DarkOption.IsChecked = _theme == DesktopTheme.Dark;
        DraculaOption.IsChecked = _theme == DesktopTheme.Dracula;
        AutomationProperties.SetName(SystemOption, SystemLabel.Text);
        ThemeCards.SizeChanged += (_, args) => ArrangeThemes(args.NewSize.Width < 440);
        RegisterThemeOption(LightOption, LightLabel, DesktopTheme.Light);
        RegisterThemeOption(DarkOption, DarkLabel, DesktopTheme.Dark);
        RegisterThemeOption(DraculaOption, DraculaLabel, DesktopTheme.Dracula);
        AutoMergeLabel.Text = UiText.Get("AutoMergePreference");
        AutoMergeHint.Text = UiText.Get("AutoMergePreferenceHint");
        AutomationProperties.SetName(AutoMergeOption, AutoMergeLabel.Text);
        AutoMergeOption.IsChecked = preferences.AutoMerge;
        ShowReasoningLabel.Text = UiText.Get("ShowReasoning");
        ShowReasoningHint.Text = UiText.Get("ShowReasoningHint");
        AutomationProperties.SetName(ShowReasoningOption, ShowReasoningLabel.Text);
        ShowReasoningOption.IsChecked = preferences.ShowReasoning;
        GroupReadLabel.Text = UiText.Get("GroupReadAndSearch");
        GroupReadHint.Text = UiText.Get("GroupReadAndSearchHint");
        AutomationProperties.SetName(GroupReadOption, GroupReadLabel.Text);
        GroupReadOption.IsChecked = preferences.GroupReadAndSearch;
        OpenSignInLinksLabel.Text = UiText.Get("OpenSignInLinks");
        OpenSignInLinksHint.Text = UiText.Get("OpenSignInLinksHint");
        AutomationProperties.SetName(OpenSignInLinksOption, OpenSignInLinksLabel.Text);
        OpenSignInLinksOption.IsChecked = preferences.OpenSignInLinks;
        BehaviorLabel.Text = UiText.Get("BehaviorHeading");
        ProjectBehaviorLabel.Text = UiText.Get("ProjectBehaviorHeading");
        ProjectBehaviorHint.Text = UiText.Get("ProjectBehaviorHint");
        InstructionsHint.Text = UiText.Get("ProjectInstructionsHint");
        MaxHopsLabel.Text = UiText.Get("MaxHops");
        MaxHopsHint.Text = UiText.Get("MaxHopsHint");
        LineIcon.Label(DecreaseDepth, UiText.Get("DecreaseDelegationDepth"));
        LineIcon.Label(IncreaseDepth, UiText.Get("IncreaseDelegationDepth"));
        DecreaseDepth.Click += (_, _) => SetDepth(_depth - 1);
        IncreaseDepth.Click += (_, _) => SetDepth(_depth + 1);
        SetDepth(preferences.MaxDelegationHops);
        var permissionLabel = UiText.Get("DefaultPermission");
        DefaultPermissionLabel.Text = permissionLabel;
        AutomationProperties.SetName(DefaultPermissionPicker, permissionLabel);
        DefaultPermissionPicker.ItemsSource = DefaultModes.Select(mode => UiText.Get("Mode" + mode)).ToArray();
        ProjectOptions.SizeChanged += (_, args) => DefaultPermissionPicker.Width = AutoApprovalPolicyPicker.Width = args.NewSize.Width < 500 ? 130 : 220;
        DefaultPermissionPicker.SelectedIndex = Math.Max(0, Array.IndexOf(DefaultModes, preferences.DefaultPermission));
        AutoApprovalPolicyLabel.Text = UiText.Get("ChatAutoApprovalPolicy");
        AutoApprovalPolicyHint.Text = UiText.Get("ChatAutoApprovalPolicyHint");
        AutomationProperties.SetName(AutoApprovalPolicyPicker, AutoApprovalPolicyLabel.Text);
        AutoApprovalPolicyPicker.ItemsSource = AutoPolicies.Select(policy => UiText.Get("ChatAutoApprovalPolicy" + policy)).ToArray();
        AutoApprovalPolicyPicker.SelectedIndex = Math.Max(0, Array.IndexOf(AutoPolicies, preferences.AutoApprovalPolicy));
        SaveButton.Content = UiText.Get("Save");
        SaveButton.IsVisible = !appearance;
        SaveButton.Click += (_, _) => Save();
        if (appearance)
        {
            ShowReasoningOption.IsCheckedChanged += (_, _) => Save();
            GroupReadOption.IsCheckedChanged += (_, _) => Save();
            OpenSignInLinksOption.IsCheckedChanged += (_, _) => Save();
            SystemOption.Click += (_, _) => Save();
            LightOption.Click += (_, _) => Save();
            DarkOption.Click += (_, _) => Save();
            DraculaOption.Click += (_, _) => Save();
        }

        void Save() => Saved?.Invoke(preferences with
        {
            Theme = _theme,
            ShowReasoning = ShowReasoningOption.IsChecked == true,
            GroupReadAndSearch = GroupReadOption.IsChecked == true,
            DefaultPermission = DefaultModes[Math.Max(0, DefaultPermissionPicker.SelectedIndex)],
            AutoApprovalPolicy = AutoPolicies[Math.Max(0, AutoApprovalPolicyPicker.SelectedIndex)],
            AutoMerge = AutoMergeOption.IsChecked == true,
            OpenSignInLinks = OpenSignInLinksOption.IsChecked == true,
            MaxDelegationHops = _depth
        }, InstructionsPanel.IsVisible ? ProjectInstructions.Text?.Trim() : null);
    }

    internal void SetProjectSections(Control selector, Control shared)
    {
        ProjectSelectorHost.Content = selector;
        ProjectSelectorHost.IsVisible = true;
        SharedSettingsHost.Content = shared;
        SharedSettingsHost.IsVisible = true;
    }

    private void ArrangeThemes(bool compact)
    {
        ThemeCards.ColumnDefinitions[2].Width = compact ? new GridLength(0) : GridLength.Star;
        ThemeCards.ColumnDefinitions[3].Width = compact ? new GridLength(0) : GridLength.Star;
        ThemeCards.ColumnSpacing = compact ? 0 : 10;
        ThemeCards.RowSpacing = compact ? 10 : 0;
        SystemOption.Margin = DarkOption.Margin = compact ? new Thickness(0, 0, 5, 0) : default;
        LightOption.Margin = DraculaOption.Margin = compact ? new Thickness(5, 0, 0, 0) : default;
        Grid.SetRow(DarkOption, compact ? 1 : 0);
        Grid.SetRow(DraculaOption, compact ? 1 : 0);
        Grid.SetColumn(DarkOption, compact ? 0 : 2);
        Grid.SetColumn(DraculaOption, compact ? 1 : 3);
    }

    private void SetDepth(int value)
    {
        _depth = Math.Clamp(value, 1, 12);
        MaxHopsValue.Text = _depth.ToString();
        AutomationProperties.SetName(MaxHopsValue, $"{MaxHopsLabel.Text} · {MaxHopsValue.Text}");
        DecreaseDepth.IsEnabled = _depth > 1;
        IncreaseDepth.IsEnabled = _depth < 12;
    }

    private void RegisterThemeOption(RadioButton option, TextBlock label, DesktopTheme theme)
    {
        label.Text = UiText.Get("Theme" + theme);
        AutomationProperties.SetName(option, label.Text);
        option.Click += (_, _) => SelectTheme(theme);
    }

    private void SelectTheme(DesktopTheme theme) => _theme = theme;
}
