using Avalonia;
using Velopack;

namespace Parley.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().SetArgs(args).SetAutoApplyOnStartup(false).Run();
        var app = AppBuilder.Configure<App>().UsePlatformDetect();
        app.StartWithClassicDesktopLifetime(args);
    }
}
