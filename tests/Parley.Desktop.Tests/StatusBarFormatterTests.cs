using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class StatusBarFormatterTests
{
    [DataTestMethod]
    [DataRow(0L, "0")]
    [DataRow(999L, "999")]
    [DataRow(1_250L, "1.3k")]
    [DataRow(48_400L, "48k")]
    [DataRow(2_400_000L, "2.4M")]
    public void FormatsTokenCountsCompactly(long value, string expected)
    {
        Assert.AreEqual(expected, StatusBarFormatter.Tokens(value));
    }

    [TestMethod]
    public void SummarizesSentAndReceivedTokens()
    {
        Assert.AreEqual("↑12k ↓1.5k", StatusBarFormatter.TokenSummary(12_000, 1_500));
    }

    [TestMethod]
    public void WarnsWhenMostOfTheContextIsUsed()
    {
        var calm = StatusBarFormatter.Context(100_000, 200_000);
        var crowded = StatusBarFormatter.Context(160_000, 200_000);

        Assert.IsFalse(calm.Warning);
        StringAssert.Contains(calm.Text, "50%");
        Assert.IsTrue(crowded.Warning);
        StringAssert.Contains(crowded.Text, "20%");
    }

    [TestMethod]
    public void ReportsUnknownContextWithoutWarning()
    {
        var unknown = StatusBarFormatter.Context(10, 0);

        Assert.IsFalse(unknown.Warning);
        Assert.IsFalse(unknown.Text.Contains('%', StringComparison.Ordinal));
    }

    [TestMethod]
    public void DescribesChatStatesInPlainWords()
    {
        var starting = StatusBarFormatter.StatusText(ProjectStatus.Running, starting: true);
        var working = StatusBarFormatter.StatusText(ProjectStatus.Running, starting: false);
        var waiting = StatusBarFormatter.StatusText(ProjectStatus.NeedsInput, starting: false);
        var failed = StatusBarFormatter.StatusText(ProjectStatus.Error, starting: false);
        var ready = StatusBarFormatter.StatusText(ProjectStatus.Idle, starting: false);

        Assert.AreEqual("Starting…", starting);
        Assert.AreEqual("Working…", working);
        Assert.AreEqual("Waiting for you", waiting);
        Assert.AreEqual("Needs attention", failed);
        Assert.AreEqual("Ready", ready);
    }
}
