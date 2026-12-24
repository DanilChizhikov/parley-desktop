using Avalonia;
using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class TranscriptPositionTests
{
    [TestMethod]
    public async Task FollowsLayoutChangesOnlyWhileReadingTheEnd()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(async () =>
        {
            var content = new Border { Height = 1200 };
            var scroll = new ScrollViewer { Content = content };
            var position = new TranscriptPosition(scroll);
            var window = new Window { Content = scroll, Height = 400 };
            window.Show();
            try
            {
                async Task LayoutAsync()
                {
                    window.UpdateLayout();
                    await Task.Yield();
                    window.UpdateLayout();
                }

                position.Restore(null);
                await LayoutAsync();
                Assert.AreEqual(800, scroll.Offset.Y, 1);
                content.Height = 1600;
                await LayoutAsync();
                Assert.AreEqual(1200, scroll.Offset.Y, 1);
                scroll.Offset = new Vector(0, 1120);
                await LayoutAsync();
                content.Height = 1800;
                await LayoutAsync();
                Assert.AreEqual(1120, scroll.Offset.Y, 1);
                var saved = position.SavedOffset;
                position.Restore(null);
                position.Restore(saved);
                await LayoutAsync();
                Assert.AreEqual(1120, scroll.Offset.Y, 1);
                scroll.ScrollToEnd();
                await LayoutAsync();
                Assert.IsNull(position.SavedOffset);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
