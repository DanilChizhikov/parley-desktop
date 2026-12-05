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

        var content = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
        content.Children.Add(CreateFolder("ProjectConfigurationFolder", project));
        content.Children.Add(CreateFolder("GlobalConfigurationFolder", global));
        content.Children.Add(_error);
        content.Children.Add(Heading("McpServers"));
        content.Children.Add(_servers);
        content.Children.Add(Heading("Skills"));
        if (configuration.Skills.Skills.Count == 0)
        {
            content.Children.Add(Text(UiText.Get("NoSkills")));
        }

        foreach (var skill in configuration.Skills.Skills)
        {
            content.Children.Add(Text($"{skill.Name} · {skill.Description}"));
        }

        foreach (var diagnostic in configuration.Skills.Diagnostics)
        {
            content.Children.Add(Text(UiText.Format("SkillDiagnostic", diagnostic.Path)));
        }

        Content = new ScrollViewer { Content = content };
    }

    internal void UpdateServers(IReadOnlyDictionary<string, McpServerStatus>? statuses)
    {
        _servers.Children.Clear();
        if (_configuration.McpError is not null)
        {
            _servers.Children.Add(Text(UiText.Get("McpConfigurationInvalid")));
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
            var label = UiText.Get("McpStatus" + (status?.State ?? McpServerState.None));
            var detail = status?.Code is { } code ? $" ({code})" : string.Empty;
            _servers.Children.Add(Text($"{name} · {label}{detail}"));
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
        var panel = new StackPanel { Spacing = 4, Children = { Heading(title), location, button } };
        return panel;
    }

    private static TextBlock Heading(string key) => new() { Text = UiText.Get(key), FontWeight = FontWeight.SemiBold };

    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
}
