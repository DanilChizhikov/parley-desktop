using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class LimitsFormatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void ComputesRemainingShare()
    {
        Assert.AreEqual(70d, LimitsFormat.Remaining(30, Now.AddHours(1), Now));
        Assert.AreEqual(100d, LimitsFormat.Remaining(90, Now.AddMinutes(-1), Now));
        Assert.AreEqual(0d, LimitsFormat.Remaining(140, null, Now));
        Assert.AreEqual(0d, LimitsFormat.Remaining(double.NaN, null, Now));
    }

    [TestMethod]
    public void DescribesResetCountdown()
    {
        var reset = LimitsFormat.Reset(Now.AddHours(2).AddMinutes(5), Now);

        StringAssert.StartsWith(reset, "Resets in 2h 5m · ");
        Assert.AreEqual("Reset time unknown", LimitsFormat.Reset(null, Now));
    }

    [DataTestMethod]
    [DataRow(30.0, "30m")]
    [DataRow(125.0, "2h 5m")]
    [DataRow(3_000.0, "2d 2h")]
    public void FormatsRemainingTime(double minutes, string expected)
    {
        var remaining = TimeSpan.FromMinutes(minutes);
        Assert.AreEqual(expected, DurationText.Until(remaining));
    }
}
