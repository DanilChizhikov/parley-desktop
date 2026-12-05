using Avalonia;

namespace Parley.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var app = AppBuilder.Configure<App>().UsePlatformDetect();
        app.StartWithClassicDesktopLifetime(args);
    }
}
