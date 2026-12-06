using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Shell;

internal sealed class AppTrayIcon
{
    private const string TemplateIconPath = "avares://Parley.Desktop/Assets/Brand/TrayTemplate.png";
    private const string ColorIconPath = "avares://Parley.Desktop/Assets/Brand/TrayIcon.png";

    private readonly MainWindow _window;
    private readonly TrayIcon _tray = new();

    internal AppTrayIcon(MainWindow window)
    {
        _window = window;
        var isMac = OperatingSystem.IsMacOS();
        var iconUri = new Uri(isMac ? TemplateIconPath : ColorIconPath);
        using var iconStream = AssetLoader.Open(iconUri);
        _tray.Icon = new WindowIcon(iconStream);
        _tray.ToolTipText = UiText.Get("AppTitle");
        _tray.Menu = CreateMenu();
        _tray.Clicked += (_, _) => _window.ShowFromTray();
        if (isMac)
        {
            MacOSProperties.SetIsTemplateIcon(_tray, true);
        }
    }

    internal void Attach(Application application)
    {
        var icons = new TrayIcons { _tray };
        TrayIcon.SetIcons(application, icons);
    }

    private NativeMenu CreateMenu()
    {
        var show = new NativeMenuItem(UiText.Get("TrayShow"));
        show.Click += (_, _) => _window.ShowFromTray();
        var newChat = new NativeMenuItem(UiText.Get("NewChat"));
        newChat.Click += (_, _) => _window.StartNewChatFromTray();
        var quit = new NativeMenuItem(UiText.Get("TrayQuit"));
        quit.Click += (_, _) => _window.Close();
        var separator = new NativeMenuItemSeparator();
        return new NativeMenu { show, newChat, separator, quit };
    }
}
