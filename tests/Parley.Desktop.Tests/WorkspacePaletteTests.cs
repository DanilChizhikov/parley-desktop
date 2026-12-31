using Avalonia;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorkspacePaletteTests
{
    [TestMethod]
    public async Task EachPaletteSeparatesFramePanelsAndWorkspace()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(() =>
        {
            var themes = Enum.GetValues<DesktopTheme>();
            for (var index = 0; index < themes.Length; index++)
            {
                var theme = themes[index];
                if (theme is DesktopTheme.None or DesktopTheme.System)
                    continue;

                var variant = DesktopThemes.Variant(theme);
                var app = Application.Current!;
                Assert.IsTrue(app.TryGetResource("ParleyChromeBrush", variant, out var frame));
                Assert.IsTrue(app.TryGetResource("ParleySidebarBrush", variant, out var panel));
                Assert.IsTrue(app.TryGetResource("ParleyCardBrush", variant, out var canvas));
                var gradient = (ILinearGradientBrush)frame!;
                var background = ((ISolidColorBrush)panel!).Color;
                Assert.AreNotEqual(background, ((ISolidColorBrush)canvas!).Color);
                Assert.AreNotEqual(gradient.GradientStops[0].Color, gradient.GradientStops[1].Color);
                Assert.IsFalse(gradient.GradientStops.Any(stop => stop.Color == background));
            }
            return Task.FromResult(true);
        }, timeout.Token);
    }
}
