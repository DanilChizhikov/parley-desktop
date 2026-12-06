using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Core.Mcp;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Configuration;

internal sealed class ConfigurationDialog : Window
{
    private readonly StackPanel _servers = new() { Spacing = 4 };
    private readonly ProjectConfiguration _configuration;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };

    internal ConfigurationDialog(ProjectConfiguration configuration, string project, string global)
    {
        _configuration = configuration;
        Title = UiText.Get("ProjectConfiguration");
        Width = 560;
        Height = 560;
        MinWidth = 400;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("dialog");
        _error.Classes.Add("danger");

        var content = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
        content.Children.Add(CreateFolder("ProjectConfigurationFolder", project));
        content.Children.Add(CreateFolder("GlobalConfigurationFolder", global));
        content.Children.Add(_error);
        content.Children.Add(Heading("McpServers"));
        content.Children.Add(Section(_servers));
        content.Children.Add(Heading("Skills"));
        if (configuration.Skills.Skills.Count == 0)
        {
            var empty = Text(UiText.Get("NoSkills"));
            empty.Classes.Add("muted");
            content.Children.Add(empty);
        }

        var skills = configuration.Skills.Skills;
        for (var i = 0; i < skills.Count; i++)
        {
            var skill = skills[i];
            content.Children.Add(Text($"{skill.Name} · {skill.Description}"));
        }

        var diagnostics = configuration.Skills.Diagnostics;
        for (var i = 0; i < diagnostics.Count; i++)
        {
            var diagnostic = diagnostics[i];
            var warning = Text(UiText.Format("SkillDiagnostic", diagnostic.Path));
            warning.Classes.Add("warning");
            content.Children.Add(warning);
        }

        Content = new ScrollViewer { Content = content };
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
            var item = Text($"{name} · {label}{detail}");
            item.Classes.Set("success", state == McpServerState.Ready);
            item.Classes.Set("danger", state == McpServerState.Failed);
            _servers.Children.Add(item);
        }
    }

    private Control CreateFolder(string title, string path)
    {
        var button = new Button { Content = UiText.Get("OpenFolder"), IsEnabled = Directory.Exists(path) };
        button.Click += async (_, _) =>
        {
            try
            {
                var directory = new DirectoryInfo(path);
                _error.IsVisible = !await Launcher.LaunchDirectoryInfoAsync(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _error.IsVisible = true;
            }

            _error.Text = UiText.Get("OpenFolderFailed");
        };
        var location = Text(path);
        location.Classes.Add("path");
        var heading = Heading(title);
        var panel = new StackPanel { Spacing = 6, Children = { heading, location, button } };
        return Section(panel);
    }

    private static Border Section(Control content)
    {
        var border = new Border { Child = content };
        border.Classes.Add("inset");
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
