using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Workspace;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class SidePanelTests
{
    [TestMethod]
    public async Task DraggingChangesWidthInBothDirectionsAndReopeningKeepsIt()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyWidthAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyWidthAsync(CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("parley-width-");
        var window = new MainWindow(folder.FullName, preview: true) { StartScreen = "nochat", Width = 1300 };
        window.Show();
        try
        {
            var splitter = window.FindControl<GridSplitter>("SidePanelSplitter")!;
            var panel = window.FindControl<Grid>("SidePanel")!;
            var toggle = window.FindControl<Button>("ChatDetailsButton")!;
            while (panel.Bounds.Width < 260 || !toggle.IsEffectivelyEnabled)
            {
                await Task.Delay(20, token);
            }

            void Drag(double delta)
            {
                var point = new Point(3, 60);
                var start = splitter.TranslatePoint(point, window)!.Value;
                var end = new Point(start.X + delta, start.Y);
                window.MouseMove(start);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                window.MouseUp(end, MouseButton.Left);
                window.UpdateLayout();
            }

            var initial = panel.Bounds.Width;
            Drag(-100);
            Assert.IsTrue(panel.Bounds.Width > initial);
            await Task.Delay(600, token);
            Drag(45);
            var resized = panel.Bounds.Width;
            Assert.AreEqual(initial + 55, resized, 2);
            var locks = new OperatingSystemSessionFileLocks();
            var store = new WorkspaceStore(folder.FullName, locks);
            while (Math.Abs((await store.ReadAsync(token)).Preferences.SidePanelWidth - resized) > 2)
            {
                await Task.Delay(20, token);
            }

            var close = new RoutedEventArgs(Button.ClickEvent);
            toggle.RaiseEvent(close);
            window.UpdateLayout();
            Assert.IsFalse(panel.IsVisible);
            var open = new RoutedEventArgs(Button.ClickEvent);
            toggle.RaiseEvent(open);
            window.UpdateLayout();
            Assert.AreEqual(resized, panel.Bounds.Width, 1);
        }
        finally
        {
            window.Close();
        }

        return true;
    }
}
