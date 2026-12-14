using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal sealed class SharedSettingsEditor : StackPanel
{
    private readonly TextBox _directories = new() { AcceptsReturn = true, MinHeight = 64, TextWrapping = TextWrapping.Wrap };
    private readonly ToggleSwitch _standardFiles = new() { OnContent = null, OffContent = null, MinWidth = 0 };
    private readonly TextBox _files = new() { AcceptsReturn = true, MinHeight = 48, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _instructions = new() { AcceptsReturn = true, MinHeight = 96, TextWrapping = TextWrapping.Wrap };

    internal event Action<ProjectSharedSettings>? Saved;
    internal event Action? TrustRequested;

    internal SharedSettingsEditor(ProjectSharedSettings settings, bool trusted)
    {
        Spacing = 12;
        var title = Typography.Text(UiText.Get("SharedSettingsTitle"), "heading");
        var hint = Typography.Text(UiText.Get("SharedSettingsHint"), "muted small");
        hint.TextWrapping = TextWrapping.Wrap;
        _directories.Text = string.Join('\n', settings.ExtraDirectories);
        _directories.PlaceholderText = "../shared-library";
        AutomationProperties.SetName(_standardFiles, UiText.Get("SharedStandardFiles"));
        _standardFiles.IsChecked = settings.UseInstructionFiles;
        _files.Text = string.Join('\n', settings.InstructionFiles);
        _files.PlaceholderText = "docs/AGENT_NOTES.md";
        _instructions.Text = settings.Instructions;
        var save = new Button { Content = UiText.Get("Save"), HorizontalAlignment = HorizontalAlignment.Right };
        save.Classes.Add("primary");
        save.Click += (_, _) => Saved?.Invoke(Read());
        var heading = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { title } };
        if (!trusted && !settings.IsEmpty)
        {
            var warning = new Border { Child = Typography.Text(UiText.Get("SharedSettingsTrustBadge"), "small") };
            warning.Classes.AddRange(["badge", "warning"]);
            ToolTip.SetTip(warning, UiText.Get("SharedSettingsUntrusted"));
            var trust = new Button { Content = UiText.Get("Trust") };
            trust.Classes.Add("small");
            trust.Click += (_, _) => TrustRequested?.Invoke();
            heading.Children.Add(warning);
            heading.Children.Add(trust);
        }
        Children.Add(heading);
        Children.Add(hint);
        var rows = new StackPanel();
        rows.Children.Add(Field("SharedExtraDirectories", _directories, "SharedOnePerLine"));
        rows.Children.Add(Divider());
        rows.Children.Add(Field("SharedStandardFiles", _standardFiles, null));
        rows.Children.Add(Divider());
        rows.Children.Add(Field("SharedInstructionFiles", _files, "SharedOnePerLine"));
        rows.Children.Add(Divider());
        rows.Children.Add(Field("SharedInstructions", _instructions, null));
        var list = new Border { Child = rows };
        list.Classes.Add("settings-list");
        Children.Add(list);
        Children.Add(save);
    }

    private static Control Field(string label, Control input, string? hint)
    {
        var name = UiText.Get(label);
        AutomationProperties.SetName(input, name);
        var panel = new StackPanel { Spacing = 4, Children = { Typography.Text(name, "label") } };
        if (hint is not null)
        {
            var description = Typography.Text(UiText.Get(hint), "muted small");
            description.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(description);
        }
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16, Children = { panel, input } };
        row.Classes.Add("settings-row");
        Grid.SetColumn(input, 1);
        if (input is TextBox)
        {
            row.SizeChanged += (_, args) =>
            {
                var stacked = args.NewSize.Width < 540 || label == "SharedInstructions";
                row.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(260);
                Grid.SetColumn(input, stacked ? 0 : 1);
                Grid.SetRow(input, stacked ? 1 : 0);
                row.RowDefinitions = new RowDefinitions("Auto,Auto");
            };
        }
        return row;
    }

    private static Border Divider()
    {
        var divider = new Border();
        divider.Classes.Add("divider");
        return divider;
    }

    private static string[] Lines(string? text) =>
        (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private ProjectSharedSettings Read() => new()
    {
        ExtraDirectories = Lines(_directories.Text),
        UseInstructionFiles = _standardFiles.IsChecked == true,
        InstructionFiles = Lines(_files.Text),
        Instructions = string.IsNullOrWhiteSpace(_instructions.Text) ? null : _instructions.Text.Trim()
    };
}
