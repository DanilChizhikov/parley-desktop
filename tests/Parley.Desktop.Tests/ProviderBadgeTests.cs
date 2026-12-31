using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Appearance;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ProviderBadgeTests
{
    [TestMethod]
    public async Task CodexGlyphIsCenteredInBothBadgeSizes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyAsync, timeout.Token);
    }

    private static Task<bool> VerifyAsync()
    {
        var compact = new ProviderBadge(BackendKind.Codex, small: true);
        var normal = new ProviderBadge(BackendKind.Codex);
        var badges = new StackPanel { Children = { compact, normal } };
        var window = new Window { Content = badges, Width = 180, Height = 120 };
        window.Show();
        try
        {
            double[] scales = [1, 1.25, 1.5, 2];
            for (var i = 0; i < scales.Length; i++)
            {
                window.SetRenderScaling(scales[i]);
                window.UpdateLayout();
                VerifyCenter(compact);
                VerifyCenter(normal);
            }
            return Task.FromResult(true);
        }
        finally
        {
            window.Close();
        }
    }

    private static void VerifyCenter(ProviderBadge badge)
    {
        var glyph = (LineIcon)badge.Child!;
        var center = new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2);
        var actual = glyph.TranslatePoint(center, badge)!.Value;
        Assert.AreEqual(badge.Bounds.Width / 2, actual.X, 0.01);
        Assert.AreEqual(badge.Bounds.Height / 2, actual.Y, 0.01);
    }
}
