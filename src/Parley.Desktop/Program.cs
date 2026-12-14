using Avalonia;
using Avalonia.Media;
using Velopack;

namespace Parley.Desktop;

internal static class Program
{
    private const string DefaultFont = "avares://Parley.Desktop/Assets/Fonts#Geist";

    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().SetArgs(args).SetAutoApplyOnStartup(false).Run();
        var fonts = new FontManagerOptions { DefaultFamilyName = DefaultFont };
        var app = AppBuilder.Configure<App>().UsePlatformDetect().With(fonts);
        app.StartWithClassicDesktopLifetime(args);
    }
}
