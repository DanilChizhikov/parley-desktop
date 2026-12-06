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

                desktop.MainWindow = window;
            }
            else
            {
                desktop.MainWindow = new MainWindow();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
