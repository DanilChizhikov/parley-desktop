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
    private readonly StackPanel _directories = new() { Spacing = 6 };
    private readonly ToggleSwitch _standardFiles = new() { OnContent = null, OffContent = null, MinWidth = 0 };
    private readonly TextBox _files = new() { AcceptsReturn = true, MinHeight = 32, MaxHeight = 96, TextWrapping = TextWrapping.Wrap, Classes = { "mono" } };
    private readonly TextBox _instructions = new() { AcceptsReturn = true, MinHeight = 64, MaxHeight = 200, TextWrapping = TextWrapping.Wrap };
    private readonly Button _trust;
    private readonly Border _warning;

    internal event Action<ProjectSharedSettings>? Saved;
    internal event Action? TrustRequested;

    internal SharedSettingsEditor(ProjectSharedSettings settings, bool trusted)
    {
        Spacing = 8;
        var title = SettingsLayout.Text(UiText.Get("SharedSettingsTitle"), "heading");
        var hint = SettingsLayout.Text(UiText.Get("SharedSettingsHint"), "settings-description");
        var extraDirectories = settings.ExtraDirectories;
        for (var index = 0; index < extraDirectories.Count; index++)
        {
            AddDirectory(extraDirectories[index]);
        }

        var add = SettingsLayout.Action("AddSharedDirectory", IconGeometry.Add);
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Classes.Add("quiet");
        add.Click += (_, _) => AddDirectory(string.Empty).Focus();
        var directories = new StackPanel { Spacing = 4, Children = { _directories, add } };
        _standardFiles.IsChecked = settings.UseInstructionFiles;
        _files.Text = string.Join('\n', settings.InstructionFiles);
        _instructions.Text = settings.Instructions;
        var save = new Button
        {
            Content = UiText.Get("Save"), HorizontalAlignment = HorizontalAlignment.Right, Classes = { "primary", "small" }
        };
        save.Click += (_, _) => Saved?.Invoke(Read());
        _warning = new Border
        {
            Child = SettingsLayout.Text(UiText.Get("SharedSettingsTrustBadge"), "small"),
            Classes = { "badge", "warning" }, VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_warning, UiText.Get("SharedSettingsUntrusted"));
        _trust = SettingsLayout.Action("Trust", IconGeometry.Shield);
        _trust.HorizontalAlignment = HorizontalAlignment.Left;
        _trust.Click += (_, _) => TrustRequested?.Invoke();
        var heading = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { title, _warning } };
        SetNeedsTrust(!trusted && !settings.IsEmpty);
        Children.Add(SettingsLayout.Header(heading, _trust));
        Children.Add(hint);
        var directoryRow = Field("SharedExtraDirectories", directories, "SharedDirectoryPathHint");
        var standardFilesRow = Field("SharedStandardFiles", _standardFiles, null);
        var filesRow = Field("SharedInstructionFiles", _files, "SharedOnePerLine");
        var instructionsRow = Field("SharedInstructions", _instructions, null);
        var list = SettingsLayout.List(directoryRow, standardFilesRow, filesRow, instructionsRow);
        Children.Add(list);
        Children.Add(save);
    }

    internal void SetNeedsTrust(bool needsTrust)
    {
        _warning.IsVisible = needsTrust;
        _trust.IsVisible = needsTrust;
    }

    private TextBox AddDirectory(string value)
    {
        var path = new TextBox { Text = value, Classes = { "mono" }, PlaceholderText = "../shared-library" };
        AutomationProperties.SetName(path, UiText.Get("SharedExtraDirectories"));
        var remove = LineIcon.CompactButton(IconGeometry.Close, UiText.Get("RemoveSharedDirectory"));
        Grid.SetColumn(remove, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4, Children = { path, remove } };
        row.Tag = path;
        remove.Click += (_, _) => _directories.Children.Remove(row);
        _directories.Children.Add(row);
        return path;
    }

    private static Grid Field(string label, Control input, string? hint)
    {
        var name = UiText.Get(label);
        AutomationProperties.SetName(input, name);
        var title = SettingsLayout.Text(name, "strong");
        var labels = new StackPanel { Spacing = 3, Children = { title } };
        if (hint is not null)
        {
            var description = SettingsLayout.Text(UiText.Get(hint), "settings-description");
            labels.Children.Add(description);
        }

        var row = SettingsLayout.Row(labels, input);
        if (input is ToggleSwitch)
        {
            return row;
        }

        labels.VerticalAlignment = VerticalAlignment.Top;
        input.VerticalAlignment = VerticalAlignment.Top;
        row.RowDefinitions = new RowDefinitions("Auto,Auto");
        row.RowSpacing = 8;
        if (label == "SharedInstructions")
        {
            Grid.SetColumn(input, 0);
            Grid.SetColumnSpan(input, 2);
            Grid.SetRow(input, 1);
            return row;
        }

        row.ColumnDefinitions[1].Width = new GridLength(260);
        row.SizeChanged += (_, args) =>
        {
            var stacked = args.NewSize.Width < 510;
            row.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(260);
            Grid.SetColumn(input, stacked ? 0 : 1);
            Grid.SetRow(input, stacked ? 1 : 0);
        };
        return row;
    }

    private ProjectSharedSettings Read()
    {
        var directories = _directories.Children
            .OfType<Grid>()
            .Select(row => ((TextBox)row.Tag!).Text?.Trim())
            .OfType<string>()
            .Where(path => path.Length > 0)
            .ToArray();
        return new ProjectSharedSettings
        {
            ExtraDirectories = directories,
            UseInstructionFiles = _standardFiles.IsChecked == true,
            InstructionFiles = (_files.Text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Instructions = string.IsNullOrWhiteSpace(_instructions.Text) ? null : _instructions.Text.Trim()
        };
    }
}
