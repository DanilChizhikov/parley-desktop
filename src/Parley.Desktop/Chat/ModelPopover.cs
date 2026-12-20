using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed partial class ModelPopover : UserControl
{
    private readonly Flyout _flyout = new() { Placement = PlacementMode.Top };
    private readonly BackendModelCatalog? _catalog;
    private readonly EffortTrack _track;
    private BackendProfile _choice;
    private IReadOnlyList<string> _levels = [];

    internal ModelPopover(BackendProfile profile, BackendModelCatalog? catalog, IReadOnlyList<BackendModel> models)
    {
        InitializeComponent();
        _choice = profile;
        _catalog = catalog;
        _track = new EffortTrack(profile.Kind == BackendKind.Claude) { IsHitTestVisible = false };
        Bar.Children.Insert(0, _track);
        _flyout.Content = this;
        Picker.ItemsSource = models;
        Picker.SelectedItem = models.FirstOrDefault(m => m.Id == (profile.Model ?? string.Empty));
        Picker.ItemTemplate = new FuncDataTemplate<BackendModel>((model, _) => Typography.Text(model?.DisplayName, "small muted"));
        Warning.Text = UiText.Get("EffortWarning");
        FixedMode.Content = UiText.Get("Effort");
        PersistentLabel.Text = UiText.Get("Persistent");
        Hint.Text = UiText.Get("PersistentHint");
        UltracodeLabel.Text = UiText.Get("Ultracode");
        var chooseModel = UiText.Get("ChooseModel");
        var reasoning = UiText.Get("ReasoningEffort");
        var hint = UiText.Get("UltracodeHint");
        AutomationProperties.SetName(Picker, chooseModel);
        AutomationProperties.SetName(LevelSlider, reasoning);
        AutomationProperties.SetName(FixedMode, (string?)FixedMode.Content);
        AutomationProperties.SetName(PersistentMode, PersistentLabel.Text);
        AutomationProperties.SetName(UltracodeSwitch, UltracodeLabel.Text);
        ToolTip.SetTip(UltracodeRow, hint);
        Picker.SelectionChanged += (_, _) =>
        {
            if (Picker.SelectedItem is BackendModel selected)
            {
                var model = selected.Id.Length == 0 ? null : selected.Id;
                _choice = ModelChoice.SelectModel(_choice, model, _catalog);
                ResetLevels();
            }
        };
        FixedMode.IsCheckedChanged += (_, _) =>
        {
            if (FixedMode.IsChecked == true && _choice.Persistent)
            {
                SetPersistent(false);
            }
        };
        PersistentMode.IsCheckedChanged += (_, _) =>
        {
            if (PersistentMode.IsChecked == true && !_choice.Persistent)
            {
                SetPersistent(true);
            }
        };
        Segments.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                SetPersistent(e.Key == Key.Right);
                (_choice.Persistent ? PersistentMode : FixedMode).Focus();
                e.Handled = true;
            }
        };
        UltracodeSwitch.IsCheckedChanged += (_, _) => _choice = _choice with { Ultracode = UltracodeSwitch.IsChecked == true };
        LevelSlider.ValueChanged += (_, _) => SetLevel();
        LevelSlider.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _flyout.Hide();
                e.Handled = true;
            }
        };
        ResetLevels();
    }

    internal void Show(Button target, Action<BackendProfile> apply)
    {
        _flyout.Closed += (_, _) => apply(_choice);
        _flyout.ShowAt(target);
    }

    private void ResetLevels()
    {
        _choice = ModelChoice.Normalize(_choice, _catalog);
        var model = ModelChoice.Selected(_choice, _catalog);
        Segments.IsVisible = model?.SupportsPersistent == true;
        Grid.SetRow(Heading, Segments.IsVisible ? 2 : 0);
        Grid.SetRow(Picker, Segments.IsVisible ? 0 : 2);
        UltracodeRow.IsVisible = model?.SupportsUltracode == true;
        UltracodeSwitch.IsChecked = _choice.Ultracode;
        _levels = ModelChoice.Levels(_choice, _catalog);
        var index = 0;
        while (index < _levels.Count && _levels[index] != _choice.Effort)
        {
            index++;
        }
        LevelSlider.Maximum = Math.Max(0, _levels.Count - 1);
        LevelSlider.Value = index < _levels.Count ? index : 0;
        LevelSlider.IsEnabled = _levels.Count > 1;
        SetPersistent(_choice.Persistent);
    }

    private void SetPersistent(bool active)
    {
        _choice = _choice with { Persistent = active };
        FixedMode.IsChecked = !active;
        PersistentMode.IsChecked = active;
        Heading.IsVisible = active || _levels.Count > 0;
        Hint.IsVisible = active;
        Bar.IsVisible = !active && _levels.Count > 0;
        SetLevel();
    }

    private void SetLevel()
    {
        var maximum = _levels.Count - 1;
        var index = Math.Clamp((int)Math.Round(LevelSlider.Value), 0, Math.Max(0, maximum));
        var effort = maximum < 0 ? null : _levels[index];
        _choice = _choice with { Effort = effort };
        var fixedLevel = !_choice.Persistent;
        var max = fixedLevel && _choice.Kind == BackendKind.Claude && effort == "max";
        var ultra = fixedLevel && _choice.Kind == BackendKind.Codex && effort == "ultra";
        LevelTitle.Text = fixedLevel ? ModelChoice.Label(effort, _choice.Kind) : UiText.Get("PersistentTitle");
        LevelTitle.Classes.Set("plan", ultra);
        LevelTitle.Classes.Set("max-effort", max);
        Warning.IsVisible = max || ultra;
        _track.Set(index, maximum, Warning.IsVisible);
    }
}
