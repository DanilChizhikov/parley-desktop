using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Parley.Desktop.Appearance;

namespace Parley.Desktop;

public sealed partial class App : Application
{
    static App()
    {
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Shell.MacDockIcon.Apply(window));
        WindowBase.OwnerProperty.Changed.AddClassHandler<Window>((window, _) =>
        {
            if (window.Owner is { } owner && window.Classes.Contains("dialog"))
            {
                window.RequestedThemeVariant = owner.ActualThemeVariant;
            }
        });
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Motion.Configure(Styles);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var preview = desktop.Args?.Contains("--preview", StringComparer.Ordinal) == true;
            if (preview)
            {
                var directory = System.IO.Directory.CreateTempSubdirectory("parley-preview-");
                var window = new MainWindow(directory.FullName, preview: true);
                var arguments = desktop.Args ?? [];
                window.StartScreen = ReadArgument(arguments, "--screen");
                window.StartDialog = ReadArgument(arguments, "--dialog");
                window.StartFile = ReadArgument(arguments, "--file");
                window.StartToast = ReadArgument(arguments, "--toast");
                window.StartSplit = arguments.Contains("--split", StringComparer.Ordinal);
                var size = ReadArgument(arguments, "--size")?.Split('x', 2);
                if (size is { Length: 2 } && int.TryParse(size[0], out var width) && int.TryParse(size[1], out var height) &&
                    width >= window.MinWidth && height >= window.MinHeight)
                {
                    window.Width = width;
                    window.Height = height;
                }
                var position = Array.IndexOf(arguments, "--scenario");
                if (position >= 0 && position + 1 < arguments.Length &&
                    Enum.TryParse<Chat.PreviewScenario>(arguments[position + 1], ignoreCase: true, out var scenario))
                {
                    window.StartScenario = scenario;
                }

                var details = Array.IndexOf(arguments, "--details");
                if (details >= 0 && details + 1 < arguments.Length &&
                    Enum.TryParse<Chat.ChatDetailsSection>(arguments[details + 1], ignoreCase: true, out var section))
                {
                    window.StartDetails = section;
                }

                var settings = Array.IndexOf(arguments, "--settings");
                if (settings >= 0 && settings + 1 < arguments.Length &&
                    Enum.TryParse<Settings.SettingsCategory>(arguments[settings + 1], ignoreCase: true, out var category))
                {
                    window.StartSettings = category;
                }

                var theme = Array.IndexOf(arguments, "--theme");
                if (theme >= 0 && theme + 1 < arguments.Length &&
                    Enum.TryParse<Workspace.DesktopTheme>(arguments[theme + 1], ignoreCase: true, out var selected))
                {
                    window.StartTheme = selected;
                }

                desktop.MainWindow = window;
            }
            else
            {
                var window = new MainWindow();
                desktop.MainWindow = window;
                var tray = new Shell.AppTrayIcon(window);
                tray.Attach(this);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static string? ReadArgument(string[] arguments, string name)
    {
        var index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }
}
