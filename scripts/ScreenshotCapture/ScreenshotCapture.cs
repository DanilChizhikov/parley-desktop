using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Properties;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Screenshots;

public static class ScreenshotCapture
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var fonts = new FontManagerOptions { DefaultFamilyName = "avares://Parley.Desktop/Assets/Fonts#Geist" };
        var platform = new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false };
        return AppBuilder.Configure<App>().UseSkia().With(fonts).UseHeadless(platform);
    }

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 3 || args[0] is not ("showcase" or "agents" or "lead" or "images" or "usages"))
        {
            Console.Error.WriteLine("Expected: <showcase|agents|lead|images|usages> <temporary-parent> <output-png>");
            return 2;
        }

        var locale = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = locale;
        CultureInfo.DefaultThreadCurrentUICulture = locale;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var session = HeadlessUnitTestSession.StartNew(typeof(ScreenshotCapture), AvaloniaTestIsolationLevel.PerAssembly);
        try
        {
            var capture = session.Dispatch(() => CaptureAsync(args, timeout.Token), timeout.Token);
            await capture.WaitAsync(timeout.Token);
            await Task.Run(session.Dispose).WaitAsync(timeout.Token);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Could not capture {args[0]}: {error.Message}");
            Environment.Exit(1);
            return 1;
        }
    }

    private static async Task<bool> CaptureAsync(string[] args, CancellationToken token)
    {
        var scene = args[0];
        var name = $"preview-{scene}-{Guid.NewGuid():N}";
        var path = Path.Combine(args[1], name);
        var directory = Directory.CreateDirectory(path);
        var window = new MainWindow(directory.FullName, preview: true)
        {
            Width = 1350,
            Height = scene is "images" or "lead" ? 950 : 850,
            StartScenario = scene switch { "agents" => PreviewScenario.Subagents, "lead" => PreviewScenario.Lead, "images" => PreviewScenario.Images, _ => PreviewScenario.Showcase },
            StartDetails = scene == "showcase" ? ChatDetailsSection.Todos : ChatDetailsSection.None,
            StartScreen = scene is "agents" or "lead" ? scene : null,
            StartTheme = scene == "agents" ? DesktopTheme.Light : DesktopTheme.Dark,
            StartFile = scene == "usages" ? "usages" : null,
        };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        window.SetRenderScaling(2);
        try
        {
            await AwaitSceneAsync(window, scene, token);
            await PrepareSceneAsync(window, scene, token);
            window.UpdateLayout();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
            frame.Save(args[2], PngBitmapEncoderOptions.Default);
            Console.WriteLine($"Captured {scene}: {frame.PixelSize}");
        }
        finally
        {
            window.Close();
            await closed.Task.WaitAsync(token);
        }

        return true;
    }

    private static async Task AwaitSceneAsync(MainWindow window, string scene, CancellationToken token)
    {
        while (!IsReady(window) || !HasScene(window, scene))
        {
            token.ThrowIfCancellationRequested();
            window.UpdateLayout();
            await Task.Delay(50, token);
        }
    }

    private static bool IsReady(MainWindow window)
    {
        var status = window.FindControl<StatusBar>("AppStatusBar");
        var ready = UiText.Get("StatusBarReady");
        return status?.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == ready) == true;
    }

    private static bool HasScene(MainWindow window, string scene)
    {
        var visuals = window.GetVisualDescendants();
        return scene switch
        {
            "agents" => visuals.OfType<Border>().Count(item => item.IsEffectivelyVisible && item.Classes.Contains("agent-node")) >= 3,
            "lead" => HasLeadLedger(window),
            "images" => visuals.OfType<ImageGalleryBlock>().Any(gallery => gallery.IsEffectivelyVisible &&
                gallery.GetVisualDescendants().OfType<Button>().Count(item => item.Classes.Contains("chat-image-card")) >= 2) &&
                visuals.OfType<Button>().Count(item => item.IsEffectivelyVisible && item.Classes.Contains("chat-image-card")) >= 3,
            "usages" => FindUsageLens(window) is not null,
            _ => visuals.OfType<Border>().Any(item => item.IsEffectivelyVisible && item.Classes.Contains("diff")) &&
                window.FindControl<ChatPaneView>("ActiveChatPane")?.UsageLimits.IsEffectivelyVisible == true,
        };
    }

    private static bool HasLeadLedger(MainWindow window)
    {
        var rows = window.GetVisualDescendants().OfType<Button>()
            .Where(item => item.IsEffectivelyVisible && item.Classes.Contains("lead-row")).ToArray();
        if (rows.Length != 3)
        {
            return false;
        }

        var statuses = rows.SelectMany(row => row.GetVisualDescendants().OfType<Border>())
            .Where(item => item.IsEffectivelyVisible && item.Classes.Contains("lead-tag"))
            .Select(item => (item.Child as TextBlock)?.Text).ToArray();
        return statuses.Contains("Accepted") && statuses.Contains("Blocked") && statuses.Contains("Queued");
    }

    private static Button? FindUsageLens(MainWindow window)
    {
        var count = UiText.Format("CodeUsageMany", 2);
        var name = $"Label · {count}";
        return window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    }

    private static async Task PrepareSceneAsync(MainWindow window, string scene, CancellationToken token)
    {
        if (scene is not ("images" or "usages"))
        {
            return;
        }

        var close = window.FindControl<Button>("CloseDetailsButton");
        if (close?.IsEffectivelyVisible == true)
        {
            var click = new RoutedEventArgs(Button.ClickEvent);
            close.RaiseEvent(click);
        }

        await Task.Yield();
        window.UpdateLayout();
        if (scene == "images")
        {
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane") ?? throw new InvalidOperationException("No chat pane.");
            pane.TranscriptScroll.Offset = new Vector(0, 0);
        }
        else
        {
            var lens = FindUsageLens(window) ?? throw new InvalidOperationException("No Label usage count.");
            var click = new RoutedEventArgs(Button.ClickEvent);
            lens.RaiseEvent(click);
            while (!window.GetVisualDescendants().OfType<UsageResultsPanel>().Any(panel => panel.IsEffectivelyVisible &&
                panel.GetVisualDescendants().OfType<ListBox>().Any(list => list.Items.Count == 3)))
            {
                token.ThrowIfCancellationRequested();
                window.UpdateLayout();
                await Task.Delay(50, token);
            }
        }

        await Task.Yield();
        window.UpdateLayout();
    }
}
