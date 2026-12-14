using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Core.Mcp;
using Parley.Desktop.Properties;
using Parley.Desktop.Appearance;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationPanel : UserControl
{
    private readonly StackPanel _servers = new() { Spacing = 4 };
    private ProjectConfiguration _configuration;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private IReadOnlyList<string> _disabled = [];

    internal event Action<string, bool>? DefaultChanged;
    internal event Action? ImportRequested;

    internal ConfigurationPanel(ProjectConfiguration configuration, string project, string global)
    {
        _configuration = configuration;
        _error.Classes.Add("danger");

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(Heading("ConfigurationFolders"));
        var folders = new StackPanel
        {
            Children = { CreateFolder("GlobalConfigurationFolder", global), CreateFolder("ProjectConfigurationFolder", project) }
        };
        content.Children.Add(Section(folders));
        content.Children.Add(_error);
        var import = new Button { Content = UiText.Get("ImportMcp") };
        import.Click += (_, _) => ImportRequested?.Invoke();
        var heading = Heading("McpServers");
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { heading, import } };
        Grid.SetColumn(import, 1);
        content.Children.Add(header);
        content.Children.Add(Section(_servers));
        content.Children.Add(Heading("Skills"));
        if (configuration.Skills.Skills.Count == 0)
        {
            var empty = Text(UiText.Get("NoSkills"));
            empty.Classes.Add("muted");
            content.Children.Add(empty);
        }

        var skills = configuration.Skills.Skills;
        var skillRows = new StackPanel();
        for (var i = 0; i < skills.Count; i++)
        {
            var skill = skills[i];
            var name = Typography.Text(skill.Name, "mono");
            var description = Text(skill.Description);
            description.Classes.AddRange(["muted", "small"]);
            var labels = new StackPanel { Spacing = 3, Children = { name, description } };
            var icon = new LineIcon { Data = IconGeometry.Zap, Width = 14, Height = 14 };
            icon.Classes.Add("muted");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { icon, labels } };
            Grid.SetColumn(labels, 1);
            row.Classes.Add("settings-row");
            skillRows.Children.Add(row);
        }
        content.Children.Add(Section(skillRows));

        var diagnostics = configuration.Skills.Diagnostics;
        for (var i = 0; i < diagnostics.Count; i++)
        {
            var diagnostic = diagnostics[i];
            var warning = Text(UiText.Format("SkillDiagnostic", diagnostic.Path));
            warning.Classes.Add("warning");
            content.Children.Add(warning);
        }

        Content = content;
    }

    internal void UpdateServers(IReadOnlyDictionary<string, McpServerStatus>? statuses)
    {
        _servers.Children.Clear();
        if (_configuration.McpError is not null)
        {
            var error = Text(UiText.Get("McpConfigurationInvalid"));
            error.Classes.Add("danger");
            _servers.Children.Add(error);
        }
        else if (_configuration.Servers.Count == 0)
        {
            _servers.Children.Add(Text(UiText.Get("NoMcpServers")));
        }

        var names = _configuration.Servers;
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i];
            var status = statuses?.GetValueOrDefault(name);
            var state = status?.State ?? McpServerState.None;
            var label = UiText.Get("McpStatus" + state);
            var detail = status?.Code is { } code ? $" ({code})" : string.Empty;
            var title = Typography.Text(name, "mono");
            var statusText = Text(label + detail);
            statusText.Classes.Add("small");
            statusText.Classes.Set("success", state == McpServerState.Ready);
            statusText.Classes.Set("danger", state == McpServerState.Failed);
            statusText.Classes.Set("muted", state is not (McpServerState.Ready or McpServerState.Failed));
            var text = new StackPanel { Spacing = 3, Children = { title, statusText } };
            var toggle = new ToggleSwitch
            {
                IsChecked = !_disabled.Contains(name, StringComparer.Ordinal), OnContent = null, OffContent = null,
                MinWidth = 0, VerticalAlignment = VerticalAlignment.Center
            };
            var hint = UiText.Get("InNewChats");
            AutomationProperties.SetName(toggle, name + " · " + hint);
            ToolTip.SetTip(toggle, hint);
            toggle.IsCheckedChanged += (_, _) => DefaultChanged?.Invoke(name, toggle.IsChecked == true);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { text, toggle } };
            row.Classes.Add("settings-row");
            Grid.SetColumn(toggle, 1);
            _servers.Children.Add(row);
        }
    }

    internal void ShowDefaults(IReadOnlyList<string> disabled) => _disabled = disabled;

    internal void RefreshConfiguration(ProjectConfiguration configuration, IReadOnlyDictionary<string, McpServerStatus>? statuses)
    {
        _configuration = configuration;
        UpdateServers(statuses);
    }

    private Control CreateFolder(string title, string path)
    {
        var button = new Button { Content = UiText.Get("OpenFolder"), IsEnabled = Directory.Exists(path) };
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
        var location = Text(path);
        location.Classes.Add("path");
        var heading = Text(UiText.Get(title));
        var text = new StackPanel { Spacing = 3, Children = { heading, location } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { text, button } };
        row.Classes.Add("settings-row");
        Grid.SetColumn(button, 1);
        return row;
    }

    private static Border Section(Control content)
    {
        var border = new Border { Child = content };
        border.Classes.Add("settings-list");
        return border;
    }

    private static TextBlock Heading(string key)
    {
        var heading = Text(UiText.Get(key));
        heading.Classes.Add("heading");
        return heading;
    }

    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
}
