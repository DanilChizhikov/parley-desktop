using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal sealed class SharedSettingsEditor : StackPanel
{
    private readonly TextBox _directories = new() { AcceptsReturn = true, MinHeight = 64, TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _standardFiles = new();
    private readonly TextBox _files = new() { AcceptsReturn = true, MinHeight = 48, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _instructions = new() { AcceptsReturn = true, MinHeight = 96, TextWrapping = TextWrapping.Wrap };

    internal event Action<ProjectSharedSettings>? Saved;

    internal SharedSettingsEditor(ProjectSharedSettings settings, bool trusted)
    {
        Spacing = 12;
        var title = Typography.Text(UiText.Get("SharedSettingsTitle"), "heading");
        var hint = Typography.Text(UiText.Get("SharedSettingsHint"), "muted small");
        hint.TextWrapping = TextWrapping.Wrap;
        _directories.Text = string.Join('\n', settings.ExtraDirectories);
        _directories.PlaceholderText = "../shared-library";
        _standardFiles.Content = UiText.Get("SharedStandardFiles");
        _standardFiles.IsChecked = settings.UseInstructionFiles;
        _files.Text = string.Join('\n', settings.InstructionFiles);
        _files.PlaceholderText = "docs/AGENT_NOTES.md";
        _instructions.Text = settings.Instructions;
        var save = new Button { Content = UiText.Get("Save"), HorizontalAlignment = HorizontalAlignment.Right };
        save.Classes.Add("primary");
        save.Click += (_, _) => Saved?.Invoke(Read());
        Children.Add(title);
        Children.Add(hint);
        if (!trusted && !settings.IsEmpty)
        {
            var warning = new Border { Child = Typography.Text(UiText.Get("SharedSettingsUntrusted"), "small"), Padding = new Thickness(10, 8) };
            warning.Classes.Add("callout");
            warning.Classes.Add("warning");
            Children.Add(warning);
        }

        Children.Add(Field("SharedExtraDirectories", _directories, "SharedOnePerLine"));
        Children.Add(_standardFiles);
        Children.Add(Field("SharedInstructionFiles", _files, "SharedOnePerLine"));
        Children.Add(Field("SharedInstructions", _instructions, null));
        Children.Add(save);
    }

    private static Control Field(string label, Control input, string? hint)
    {
        var panel = new StackPanel { Spacing = 4, Children = { Typography.Text(UiText.Get(label), "label"), input } };
        if (hint is not null)
        {
            panel.Children.Add(Typography.Text(UiText.Get(hint), "caption"));
        }

        return panel;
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
