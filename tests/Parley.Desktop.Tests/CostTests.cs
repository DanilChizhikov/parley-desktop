using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Usage;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class CostTests
{
    [TestMethod]
    public void EstimatesCostFromModelPrices()
    {
        var turn = new ChatTokenTurn(Guid.NewGuid(), "claude-sonnet-4-5") { Input = 1_000_000, Output = 100_000, CacheRead = 1_000_000 };

        Assert.AreEqual(3m + 1.5m + 0.3m, CostCalculator.Estimate(turn));
    }

    [TestMethod]
    public void ReturnsNoEstimateForUnknownModels()
    {
        var turn = new ChatTokenTurn(Guid.NewGuid(), "my-local-model") { Input = 100 };

        Assert.IsNull(CostCalculator.Estimate(turn));
        Assert.IsNotNull(ModelPriceTable.Find("openai/gpt-5-mini"));
    }

    [TestMethod]
    public void PrefersReportedCostOverEstimates()
    {
        var usage = new ChatUsage();
        var turn = Guid.NewGuid();
        usage.SetModel(turn, "claude-opus-4-1");
        usage.Add(turn, 1_000, 1_000);
        usage.AddCost(turn, 0.42m);

        Assert.AreEqual((0.42m, false), usage.Cost);
    }

    [TestMethod]
    public void TreatsLocalModelsAsFree()
    {
        var usage = new ChatUsage { FreeOfCharge = true };
        usage.Add(Guid.NewGuid(), 500, 500);

        Assert.AreEqual((0m, false), usage.Cost);
    }

    [DataTestMethod]
    [DataRow("0", false, "$0")]
    [DataRow("0.004", false, "<$0.01")]
    [DataRow("1.234", true, "≈$1.23")]
    [DataRow("12.34", false, "$12.3")]
    public void FormatsCost(string amount, bool estimated, string expected)
    {
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.AreEqual(expected, CostText.Format(value, estimated));
    }
}
