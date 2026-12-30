using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ToolbarIndicatorVisualTests
{
    private static readonly DesktopTheme[] IndicatorThemes =
    [
        DesktopTheme.Light, DesktopTheme.Dark, DesktopTheme.Dracula,
        DesktopTheme.Graphite, DesktopTheme.Sunset, DesktopTheme.Cherry, DesktopTheme.Mint
    ];

    [TestMethod]
    public async Task ApprovalShieldAndUpdatesIconStayReadableAndRoundedAcrossThemes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await DialogTests.RunAsync(async () =>
        {
            var token = timeout.Token;
            var folder = Directory.CreateTempSubdirectory("parley-toolbar-indicators-");
            var window = new MainWindow(folder.FullName, preview: true) { StartScenario = PreviewScenario.Empty, Width = 1550, Height = 820 };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var approve = window.FindControl<Button>("ChatAutoApproveButton")!;
                var dialogs = window.FindControl<DialogHost>("Dialogs")!;
                await UntilAsync(() => approve.IsEffectivelyVisible && approve.IsEffectivelyEnabled, token);
                Click(approve);
                bool IsApprovalIcon(Border item) => item.Classes.Contains("dialog-icon") && item.Classes.Contains("working");
                await UntilAsync(() =>
                {
                    window.UpdateLayout();
                    return dialogs.IsOpen && dialogs.GetVisualDescendants().OfType<Border>().Any(IsApprovalIcon);
                }, token);
                var frame = dialogs.GetVisualDescendants().OfType<Border>().Single(IsApprovalIcon);
                var shield = (LineIcon)frame.Child!;
                Assert.AreEqual(IconGeometry.ShieldCheck, shield.Data);
                Assert.AreEqual(new CornerRadius(10), frame.CornerRadius);
                var card = frame.GetVisualAncestors().OfType<Border>().Single(item => item.Classes.Contains("dialog-card"));
                foreach (var theme in IndicatorThemes)
                {
                    await ApplyThemeAsync(window, theme, token);
                    var background = Solid(frame.Background);
                    Assert.AreEqual(ResourceColor(frame, "ParleyWorkingTintBrush"), background);
                    Assert.AreEqual(ResourceColor(shield, "ParleyWorkingTextBrush"), Solid(shield.Foreground));
                    Assert.IsTrue(Contrast(shield, Composite(background, Solid(card.Background))) >= 3, $"Shield contrast in {theme}");
                }
                Click(dialogs.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, UiText.Get("ChatAutoApproveEnable"))));
                await UntilAsync(() => !dialogs.IsOpen && approve.Classes.Contains("enabled") && approve.IsEffectivelyEnabled, token);
                var toolbarShield = window.FindControl<LineIcon>("ChatAutoApproveIcon")!;
                foreach (var theme in IndicatorThemes)
                {
                    await ApplyThemeAsync(window, theme, token);
                    Assert.AreEqual(ResourceColor(approve, "ParleyWorkingTintBrush"), Solid(approve.Background));
                    Assert.AreEqual(ResourceColor(toolbarShield, "ParleyWorkingTextBrush"), Solid(toolbarShield.Foreground));
                    Assert.AreEqual(1, toolbarShield.Opacity, .001);
                    Assert.IsTrue(Contrast(toolbarShield, Composite(Solid(approve.Background), ResourceColor(approve, "ParleyCardBrush"))) >= 3, $"Enabled toolbar contrast in {theme}");
                }
                Click(window.FindControl<Button>("PreferencesButton")!);
                var settings = window.FindControl<Grid>("SettingsView")!;
                bool IsUpdatesCategory(Button button) => AutomationProperties.GetName(button) == UiText.Get("SettingsUpdates");
                await UntilAsync(() =>
                {
                    window.UpdateLayout();
                    return settings.IsEffectivelyVisible && settings.GetVisualDescendants().OfType<Button>().Any(IsUpdatesCategory);
                }, token);
                var updates = settings.GetVisualDescendants().OfType<Button>().Single(IsUpdatesCategory);
                Click(updates);
                var settingsContent = window.FindControl<ContentControl>("SettingsContent")!;
                await UntilAsync(() =>
                {
                    window.UpdateLayout();
                    return settingsContent.GetVisualDescendants().OfType<Border>().Any(IsUpdateIcon);
                }, token);
                var update = settingsContent.GetVisualDescendants().OfType<Border>().Single(IsUpdateIcon);
                var download = (LineIcon)update.Child!;
                foreach (var theme in IndicatorThemes)
                {
                    await ApplyThemeAsync(window, theme, token);
                    Assert.AreEqual(new CornerRadius(8), update.CornerRadius);
                    Assert.AreEqual(ResourceColor(update, "ParleyHoverBrush"), Solid(update.Background));
                    Assert.IsTrue(Contrast(download, Composite(Solid(update.Background), ResourceColor(update, "ParleyCardBrush"))) >= 3, $"Update icon contrast in {theme}");
                }
                update.Classes.Set("neutral", false);
                update.Classes.Set("success", true);
                download.Classes.Set("muted", false);
                download.Classes.Set("success", true);
                window.UpdateLayout();
                Assert.AreEqual(new CornerRadius(8), update.CornerRadius);
                Assert.AreEqual(ResourceColor(update, "ParleySuccessTintBrush"), Solid(update.Background));
                Assert.AreEqual(new CornerRadius(8), window.FindControl<Button>("UpdateRailButton")!.CornerRadius);
                return true;
            }
            finally
            {
                var dialogs = window.FindControl<DialogHost>("Dialogs")!;
                using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while (!closed.Task.IsCompleted)
                {
                    closeTimeout.Token.ThrowIfCancellationRequested();
                    while (dialogs.IsOpen) dialogs.Dismiss();
                    window.Close();
                    if (!closed.Task.IsCompleted) await Task.WhenAny(closed.Task, Task.Delay(25, closeTimeout.Token));
                }
                await closed.Task;
            }
        }, timeout.Token);
    }

    private static bool IsUpdateIcon(Border item) => item.Classes.Contains("dialog-icon") && item.IsEffectivelyVisible && item.Child is LineIcon icon && Equals(icon.Data, IconGeometry.Download);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task UntilAsync(Func<bool> ready, CancellationToken token)
    {
        while (!ready()) await Task.Delay(15, token);
    }
    private static async Task ApplyThemeAsync(Window window, DesktopTheme theme, CancellationToken token)
    {
        window.RequestedThemeVariant = DesktopThemes.Variant(theme);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(200, token);
        window.UpdateLayout();
    }
    private static Color Solid(IBrush? brush) => ((ISolidColorBrush)brush!).Color;
    private static Color ResourceColor(Control control, string key) => Solid((IBrush)control.FindResource(control.ActualThemeVariant, key)!);
    private static Color Composite(Color foreground, Color background, double opacity = 1)
    {
        var amount = foreground.A / 255d * opacity;
        byte Mix(byte front, byte back) => (byte)Math.Round(front * amount + back * (1 - amount));
        return Color.FromRgb(Mix(foreground.R, background.R), Mix(foreground.G, background.G), Mix(foreground.B, background.B));
    }
    private static double Contrast(LineIcon icon, Color background)
    {
        var brush = (ISolidColorBrush)icon.Foreground!;
        var foreground = Composite(brush.Color, background, icon.Opacity * brush.Opacity);
        static double Luminance(Color color)
        {
            static double Linear(byte value) { var v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
        var a = Luminance(foreground);
        var b = Luminance(background);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }
}
