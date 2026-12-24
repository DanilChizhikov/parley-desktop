using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ThinkingIndicatorTests
{
    [TestMethod]
    public void EachDotPeaksInSequenceAndReturnsToRest()
    {
        for (var index = 0; index < 3; index++)
        {
            var start = index * 150;
            Assert.AreEqual(0, ChatPaneView.ThinkingPulse(start, index), 0.001);
            Assert.AreEqual(1, ChatPaneView.ThinkingPulse(start + 390, index), 0.001);
            Assert.AreEqual(0, ChatPaneView.ThinkingPulse(start + 780, index), 0.001);
            Assert.AreEqual(1, ChatPaneView.ThinkingPulse(start + 1590, index), 0.001);
        }
    }
}
