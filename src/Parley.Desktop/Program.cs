using Avalonia;
using Avalonia.Media;
using Velopack;
using Parley.Desktop.Workspace;
using Parley.Desktop.PersonalDot.Relay;

namespace Parley.Desktop;

internal static class Program
{
    private const string DefaultFont = "avares://Parley.Desktop/Assets/Fonts#Geist";

    [STAThread]
    public static void Main(string[] args)
    {
        LiveTestProfile? profile;
        try
        {
            var path = LiveTestProfile.ReadArgument(args);
            if (path is not null && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CFFIXED_USER_HOME")))
                throw new ArgumentException("Unset CFFIXED_USER_HOME for the live test profile.");
            profile = path is null ? null : LiveTestProfile.Open(path);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine("Cannot open the isolated Parley live test profile. Check the explicit directory, marker and lease.");
            Environment.ExitCode = 1;
            return;
        }
        using var lifetime = profile;
        if (args.Contains(RelayLiveTestConnect.Option, StringComparer.Ordinal))
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                RelayLiveTestConnect.RunAsync(args, profile, Console.IsInputRedirected, Console.In, timeout.Token).GetAwaiter().GetResult();
                Console.WriteLine("Isolated relay reachable; no message was sent.");
            }
            catch (Exception)
            {
                Console.Error.WriteLine("Isolated relay setup failed. No credential or response details are logged.");
                Environment.ExitCode = 1;
            }
            return;
        }
        if (profile is null)
            VelopackApp.Build().SetArgs(args).SetAutoApplyOnStartup(false).Run();
        else
            WorkspacePaths.UseTestProfile(profile);
        var fonts = new FontManagerOptions { DefaultFamilyName = DefaultFont };
        var app = AppBuilder.Configure<App>().UsePlatformDetect().With(fonts);
        app.StartWithClassicDesktopLifetime(args);
    }
}
