using Avalonia;
using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TitleBarLayoutTests
{
    [TestMethod]
    public async Task AlignsTheMarkWithTheWindowControls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-title-");
            var window = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty" };
            window.Show();
            try
            {
                await Task.Yield();
                window.UpdateLayout();
                var bar = window.FindControl<Grid>("TitleBar")!;
                var mark = window.FindControl<Border>("WorkspaceMark")!;
                var buttons = window.FindControl<CaptionButtons>("WindowCaptionButtons")!;
                var origin = mark.TranslatePoint(default, bar)!.Value;
                Assert.AreEqual(OperatingSystem.IsMacOS() ? 82 : 14, origin.X, 0.5);
                Assert.AreEqual(19, origin.Y + mark.Bounds.Height / 2, 0.5);
                Assert.AreEqual(!OperatingSystem.IsMacOS(), buttons.IsVisible);
                if (buttons.IsVisible)
                {
                    Assert.AreEqual(132, buttons.Bounds.Width, 0.5);
                    Assert.AreEqual(bar.Bounds.Width, buttons.TranslatePoint(default, bar)!.Value.X + buttons.Bounds.Width, 0.5);
                }
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
