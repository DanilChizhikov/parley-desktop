using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ModelPopover
{
    private readonly Flyout _flyout = new() { Placement = PlacementMode.Top };
    private readonly TextBlock _title = Typography.Text(null, "label");
    private readonly TextBlock _warning = Typography.Text(UiText.Get("EffortWarning"), "muted small");
    private readonly LineIcon _bolt = new() { Data = IconGeometry.Zap, Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Slider _slider = new() { Minimum = 0, TickFrequency = 1, IsSnapToTickEnabled = true, Opacity = 0, Height = 28 };
    private readonly BackendModelCatalog? _catalog;
    private readonly EffortTrack _track;
    private readonly Grid _bar;
    private BackendProfile _choice;
    private IReadOnlyList<string> _levels = [];

    internal ModelPopover(BackendProfile profile, BackendModelCatalog? catalog, IReadOnlyList<BackendModel> models)
    {
        _choice = profile;
        _catalog = catalog;
        _track = new EffortTrack(profile.Kind == BackendKind.Claude) { IsHitTestVisible = false };
        _bar = new Grid { Height = 28, Margin = new Thickness(0, 7, 0, 0), Children = { _track, _slider } };
        _title.HorizontalAlignment = _warning.HorizontalAlignment = HorizontalAlignment.Center;
        _title.FontSize = 15;
        var heading = new Grid { Children = { _bolt, _title } };
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 232,
            ItemsSource = models,
            SelectedItem = models.FirstOrDefault(m => m.Id == (profile.Model ?? string.Empty)),
            ItemTemplate = new FuncDataTemplate<BackendModel>((model, _) => Typography.Text(model?.DisplayName, "small muted"))
        };
        picker.Classes.Add("quiet");
        AutomationProperties.SetName(picker, UiText.Get("ChooseModel"));
        AutomationProperties.SetName(_slider, UiText.Get("ReasoningEffort"));
        _flyout.Content = new StackPanel { Width = 238, Spacing = 3, Children = { heading, picker, _warning, _bar } };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is BackendModel selected)
            {
                _choice = _choice with { Model = selected.Id.Length == 0 ? null : selected.Id };
                ResetLevels();
            }
        };
        _slider.ValueChanged += (_, _) => SetLevel();
        ResetLevels();
    }

    internal void Show(Button target, Action<BackendProfile> apply)
    {
        _flyout.Closed += (_, _) => apply(_choice);
        _flyout.ShowAt(target);
    }

    private void ResetLevels()
    {
        _levels = ModelChoice.Levels(_choice, _catalog);
        var index = _choice.Effort is { } effort ? _levels.ToList().IndexOf(effort) + 1 : 0;
        _bar.IsVisible = _title.IsVisible = _levels.Count > 0;
        _slider.Maximum = Math.Max(1, _levels.Count);
        _slider.Value = index;
        SetLevel();
    }

    private void SetLevel()
    {
        var index = Math.Clamp((int)Math.Round(_slider.Value), 0, _levels.Count);
        var effort = index == 0 ? null : _levels[index - 1];
        _choice = _choice with { Effort = effort };
        _title.Text = ModelChoice.Label(effort);
        var ultra = effort is "ultra" or "ultracode";
        _warning.IsVisible = _bolt.IsVisible = ultra;
        _title.Classes.Set("plan", effort == "ultra");
        _title.Classes.Set("working", effort == "ultracode");
        _track.Set(index, _levels.Count, ultra);
    }
}
