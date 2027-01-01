using Avalonia;
using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RoundedOutlineTests
{
    [TestMethod]
    [DataRow("interaction-card", "dialog-footer", false)]
    [DataRow("dialog-card", "dialog-footer", false)]
    [DataRow("question-frame", "question-title", true)]
    public async Task BackgroundFitsInsideRoundedBorder(string container, string section, bool top)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(() =>
        {
            var inner = new Border();
            inner.Classes.Add(section);
            var outer = new Border { Child = inner };
            outer.Classes.Add(container);
            if (top)
                outer.CornerRadius = new CornerRadius(14);
            var window = new Window { Content = outer };
            window.Show();
            try
            {
                var radius = outer.CornerRadius.BottomLeft - outer.BorderThickness.Left;
                var expected = top ? new CornerRadius(radius, radius, 0, 0) : new CornerRadius(0, 0, radius, radius);
                Assert.AreEqual(expected, inner.CornerRadius);
                return Task.FromResult(true);
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
