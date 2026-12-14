using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

using Parley.Desktop.Shell;

namespace Parley.Desktop.Chat;

internal sealed class ContextHandoffDialog : DialogView<ContextHandoffChoice?>
{
    private readonly CancellationTokenSource _lifetime = new();

    internal ContextHandoffDialog(
        (string[] Messages, SavedSession[] Targets, BackendProfile[] Profiles) source,
        (bool ReturningResult, Func<Guid, bool> Unavailable) options,
        Func<string, BackendProfile, CancellationToken, Task<string>> summarize)
    {
        Title = UiText.Get(options.ReturningResult ? "ReturnResult" : "SendContext");
        Placement = DialogPlacement.Top;

        var targets = source.Targets.Select(CommandPaletteIndex.SessionLabel);
        var target = Picker(options.ReturningResult ? targets : targets.Prepend(UiText.Get("HandoffNewChat")));
        var profile = Picker(source.Profiles.Select(item => item.DisplayName));
        var summarizers = source.Profiles.Where(item => item.Kind is BackendKind.Claude or BackendKind.OpenAi).ToArray();
        var summaryProfile = Picker(summarizers.Select(item => item.DisplayName));
        var modes = new List<string> { UiText.Get("HandoffRecent") };
        if (summarizers.Length > 0)
        {
            modes.Add(UiText.Get("HandoffSummary"));
        }

        var mode = Picker(modes);
        var count = new ComboBox { ItemsSource = new[] { 1, 10, 25, 50 }, SelectedIndex = options.ReturningResult ? 0 : 1 };
        var preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var profileField = Field("HandoffNewProfile", profile);
        var countField = Field("HandoffCount", count);
        var summaryField = Field("HandoffSummaryProfile", summaryProfile);
        var fields = new StackPanel { Spacing = 8, Children = { Field("HandoffTarget", target), profileField, Field("HandoffFormat", mode), countField, summaryField } };
        var previewField = Field("HandoffPreview", preview);
        var cancel = new Button { Content = UiText.Get("CancelAction"), IsCancel = true };
        cancel.Classes.Add("quiet");
        cancel.Click += (_, _) => Close();
        var prepare = new Button();
        prepare.Classes.Add("primary");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.Classes.Add("muted");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, prepare } };
        var footer = new StackPanel { Spacing = 8, Children = { status, actions } };
        Grid.SetRow(previewField, 1);
        preview.Height = 128;
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 12, Children = { fields, previewField } };
        var symbol = options.ReturningResult ? Appearance.IconGeometry.Back : Appearance.IconGeometry.Forward;
        SetLayout(layout, footer, (symbol, null, "muted"));

        string? generated = null;
        SavedSession? SelectedTarget()
        {
            var index = target.SelectedIndex - (options.ReturningResult ? 0 : 1);
            return index >= 0 && index < source.Targets.Length ? source.Targets[index] : null;
        }

        void Refresh()
        {
            var destination = SelectedTarget();
            var wantsSummary = mode.SelectedIndex == 1;
            profileField.IsVisible = destination is null;
            summaryField.IsVisible = wantsSummary;
            countField.IsVisible = !wantsSummary;
            var total = wantsSummary ? source.Messages.Length : (int?)count.SelectedItem ?? 10;
            var snapshot = generated ?? string.Join("\n\n", source.Messages.TakeLast(total));
            preview.Text = snapshot;
            var unavailable = destination is not null && options.Unavailable(destination.Id);
            var size = UiText.Get(destination?.PendingContext is null ? "HandoffSize" : "HandoffReplace");
            status.Text = unavailable ? UiText.Get("HandoffTargetUnavailable")
                : string.Format(CultureInfo.CurrentCulture, size, snapshot.Length, (snapshot.Length + 3) / 4);
            prepare.IsEnabled = !unavailable && snapshot.Length > 0;
            prepare.Content = UiText.Get(wantsSummary && generated is null ? "GenerateSummary" : "PrepareHandoff");
        }

        target.SelectionChanged += (_, _) => Refresh();
        count.SelectionChanged += (_, _) => Refresh();
        mode.SelectionChanged += (_, _) => { generated = null; Refresh(); };
        summaryProfile.SelectionChanged += (_, _) => { generated = null; Refresh(); };
        prepare.Click += async (_, _) =>
        {
            if (SelectedTarget() is { } destination && options.Unavailable(destination.Id))
            {
                Refresh();
                return;
            }

            if (mode.SelectedIndex == 1 && generated is null)
            {
                fields.IsEnabled = false;
                prepare.IsEnabled = false;
                status.Text = UiText.Get("GeneratingSummary");
                var token = _lifetime.Token;
                try
                {
                    var summarizer = summarizers[summaryProfile.SelectedIndex];
                    var snapshot = preview.Text ?? string.Empty;
                    generated = await summarize(snapshot, summarizer, token);
                    if (!token.IsCancellationRequested)
                    {
                        Refresh();
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
                catch (Exception)
                {
                    if (!token.IsCancellationRequested)
                    {
                        Refresh();
                        status.Text = UiText.Get("HandoffSummaryFailed");
                    }
                }
                finally
                {
                    fields.IsEnabled = true;
                }

                return;
            }

            var choice = new ContextHandoffChoice(SelectedTarget()?.Id, source.Profiles[profile.SelectedIndex], preview.Text ?? string.Empty);
            Close(choice);
        };
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        Refresh();
    }

    private static ComboBox Picker(IEnumerable<string> values) => new() { ItemsSource = values.ToArray(), SelectedIndex = 0 };

    private static Grid Field(string key, Control control)
    {
        var title = UiText.Get(key);
        var label = new TextBlock { Text = title };
        label.Classes.Add("caption");
        AutomationProperties.SetName(control, title);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetRow(control, 1);
        return new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 3, Children = { label, control } };
    }
}
