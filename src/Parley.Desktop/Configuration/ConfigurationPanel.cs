using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationPanel : UserControl
{
    private readonly StackPanel _servers = new();
    private readonly ContentControl _skills = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Classes = { "danger" } };
    private readonly Dictionary<string, (ToggleSwitch Toggle, TextBlock Status, Border Dot)> _serverRows = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _disabled = [];
    private bool _syncingDefaults;

    internal WrapPanel ServerActions { get; } = new() { ItemSpacing = 6, LineSpacing = 6 };
    internal StackPanel ServerTools { get; } = new() { Spacing = 6 };
    internal WrapPanel SkillActions { get; } = new() { ItemSpacing = 6, LineSpacing = 6 };
    internal StackPanel SkillTools { get; } = new() { Spacing = 6 };

    internal event Action<string, bool>? DefaultChanged;
    internal event Action<string>? EditServerRequested;
    internal event Action<string>? EditSkillRequested;

    internal ConfigurationPanel(string? project, string global)
    {
        var globalName = UiText.Get("SettingsGlobalFolder");
        var globalLocation = Path.GetRelativePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), global);
        var globalPath = globalLocation.StartsWith("..", StringComparison.Ordinal) ? global : Path.Combine("~", globalLocation);
        var globalRow = CreateFolder(globalName, global, globalPath);
        Border folders;
        if (project is not null)
        {
            var name = Path.GetFileName(Path.GetDirectoryName(project));
            var title = UiText.Format("SettingsProjectFolder", name ?? string.Empty);
            var projectRow = CreateFolder(title, project, ".parley/mcp.json · .parley/skills/");
            folders = SettingsLayout.List(globalRow, projectRow);
        }
        else
        {
            folders = SettingsLayout.List(globalRow);
        }

        var folderSection = SettingsLayout.Section("ConfigurationFolders", folders, _error);
        var serverTitle = SettingsLayout.Text(UiText.Get("McpServers"), "heading");
        var serverHeader = SettingsLayout.Header(serverTitle, ServerActions);
        var serverList = new Border { Child = _servers, Classes = { "settings-list" } };
        var serverSection = new StackPanel { Spacing = 8, Children = { serverHeader, serverList, ServerTools } };
        var skillTitle = SettingsLayout.Text(UiText.Get("Skills"), "heading");
        var skillHeader = SettingsLayout.Header(skillTitle, SkillActions);
        var skillSection = new StackPanel { Spacing = 8, Children = { skillHeader, _skills, SkillTools } };
        Content = new StackPanel { Spacing = 22, Children = { folderSection, serverSection, skillSection } };
    }

    internal void RenderServers(ProjectConfiguration configuration, IReadOnlyList<string> editable)
    {
        _servers.Children.Clear();
        _serverRows.Clear();
        if (configuration.Servers.Count == 0)
        {
            var key = configuration.McpError is null ? "NoMcpServers" : "McpConfigurationInvalid";
            var message = SettingsLayout.Text(UiText.Get(key), configuration.McpError is null ? "settings-description" : "danger");
            message.Margin = new Thickness(14, 12);
            _servers.Children.Add(message);
        }

        for (var index = 0; index < configuration.Servers.Count; index++)
        {
            var name = configuration.Servers[index];
            var dot = new Border { Classes = { "status-dot" }, VerticalAlignment = VerticalAlignment.Center };
            var title = SettingsLayout.Text(name, "mono strong");
            var status = SettingsLayout.Text(string.Empty, "settings-description");
            var labels = new StackPanel { Spacing = 3, Children = { title, status } };
            var text = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Children = { dot, labels } };
            Grid.SetColumn(labels, 1);
            var toggle = new ToggleSwitch
            {
                IsChecked = !_disabled.Contains(name, StringComparer.Ordinal), OnContent = null, OffContent = null, MinWidth = 0
            };
            var hint = UiText.Get("InNewChats");
            LineIcon.Label(toggle, $"{name} · {hint}");
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (!_syncingDefaults)
                {
                    DefaultChanged?.Invoke(name, toggle.IsChecked == true);
                }
            };
            var toggleLabel = SettingsLayout.Text(hint, "settings-description");
            toggleLabel.VerticalAlignment = VerticalAlignment.Center;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { toggleLabel, toggle } };
            if (editable.Contains(name, StringComparer.Ordinal))
            {
                var edit = LineIcon.CompactButton(IconGeometry.Pencil, UiText.Get("EditGlobalMcpServer"));
                edit.Click += (_, _) => EditServerRequested?.Invoke(name);
                actions.Children.Add(edit);
            }

            var row = SettingsLayout.Row(text, actions);
            row.SizeChanged += (_, args) => toggleLabel.IsVisible = args.NewSize.Width >= 420;
            if (index > 0)
            {
                _servers.Children.Add(SettingsLayout.Divider());
            }

            _servers.Children.Add(row);
            _serverRows.Add(name, (toggle, status, dot));
        }
    }

    internal void UpdateServers(IReadOnlyDictionary<string, McpServerStatus>? statuses)
    {
        foreach (var (name, row) in _serverRows)
        {
            var status = statuses?.GetValueOrDefault(name);
            var state = status?.State ?? McpServerState.None;
            var label = UiText.Get("McpStatus" + state);
            var detail = status?.Code is { } code ? $" ({code})" : string.Empty;
            row.Status.Text = label + detail;
            row.Dot.Classes.Set("success", state == McpServerState.Ready);
            row.Dot.Classes.Set("info", state == McpServerState.Connecting);
            row.Dot.Classes.Set("danger", state == McpServerState.Failed);
        }
    }

    internal void ShowDefaults(IReadOnlyList<string> disabled)
    {
        _disabled = disabled;
        _syncingDefaults = true;
        try
        {
            foreach (var (name, row) in _serverRows)
            {
                row.Toggle.IsChecked = !disabled.Contains(name, StringComparer.Ordinal);
            }
        }
        finally
        {
            _syncingDefaults = false;
        }
    }

    internal void RenderSkills(ProjectConfiguration configuration, IReadOnlyList<string> editable)
    {
        var skills = configuration.Skills.Skills;
        var rows = new List<Control>();
        for (var index = 0; index < skills.Count; index++)
        {
            var skill = skills[index];
            var name = SettingsLayout.Text(skill.Name, "mono strong");
            var description = SettingsLayout.Text(skill.Description, "settings-description");
            var labels = new StackPanel { Spacing = 3, Children = { name, description } };
            var icon = new LineIcon
            {
                Data = IconGeometry.Zap, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" }
            };
            var text = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { icon, labels } };
            Grid.SetColumn(labels, 1);
            var edit = LineIcon.CompactButton(IconGeometry.Pencil, UiText.Get("EditGlobalSkill"));
            edit.IsVisible = editable.Contains(skill.Name, StringComparer.Ordinal);
            edit.Click += (_, _) => EditSkillRequested?.Invoke(skill.Name);
            rows.Add(SettingsLayout.Row(text, edit));
        }

        if (rows.Count == 0)
        {
            var empty = SettingsLayout.Text(UiText.Get("NoSkills"), "settings-description");
            empty.Margin = new Thickness(14, 12);
            rows.Add(empty);
        }

        var list = SettingsLayout.List(rows.ToArray());
        var content = new StackPanel { Spacing = 6, Children = { list } };
        var diagnostics = configuration.Skills.Diagnostics;
        for (var index = 0; index < diagnostics.Count; index++)
        {
            var message = UiText.Format("SkillDiagnostic", diagnostics[index].Path);
            content.Children.Add(SettingsLayout.Text(message, "warning"));
        }

        _skills.Content = content;
    }

    private Grid CreateFolder(string title, string path, string displayPath)
    {
        var button = SettingsLayout.Action("OpenFolder", IconGeometry.FolderOpen);
        button.IsEnabled = Directory.Exists(path);
        button.Click += async (_, _) =>
        {
            try
            {
                var directory = new DirectoryInfo(path);
                _error.IsVisible = TopLevel.GetTopLevel(this) is not { } top || !await top.Launcher.LaunchDirectoryInfoAsync(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _error.IsVisible = true;
            }

            _error.Text = UiText.Get("OpenFolderFailed");
        };
        var location = Typography.Text(displayPath, "path");
        location.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(location, path);
        var heading = SettingsLayout.Text(title, "strong");
        var text = new StackPanel { Spacing = 3, Children = { heading, location } };
        return SettingsLayout.Row(text, button);
    }
}
