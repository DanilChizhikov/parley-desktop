using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Parley.Desktop;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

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
                    Settings.DesktopThemes.Apply(selected);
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

        Shell.MacDockIcon.Apply();
        base.OnFrameworkInitializationCompleted();
    }
}
