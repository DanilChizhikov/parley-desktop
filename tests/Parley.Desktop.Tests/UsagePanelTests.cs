using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class UsagePanelTests
{
    [TestMethod]
    public void ModelCostsUseOnlyTheirOwnTurns()
    {
        var usage = new ChatUsage();
        var first = new ChatTokenTurn(Guid.NewGuid(), "first") { Input = 100, Output = 20, Cost = 0.3m };
        var second = new ChatTokenTurn(Guid.NewGuid(), "second") { Input = 50, Output = 40 };
        usage.Restore(first);
        usage.Restore(second);
        var models = usage.ByModel.ToDictionary(model => model.Model);
        Assert.AreEqual(120L, models["first"].Tokens);
        Assert.AreEqual((0.3m, false), models["first"].Cost);
        Assert.IsNull(models["second"].Cost);
    }

    [TestMethod]
    public async Task UsageMetersShowConsumptionAndRemainingAllowance()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-usage-");
            var window = new MainWindow(directory.FullName, preview: true)
            {
                StartScenario = PreviewScenario.ContextFull, StartDetails = ChatDetailsSection.Usage
            };
            window.Show();
            try
            {
                var panel = window.FindControl<StackPanel>("ChatDetailsContent")!;
                while (panel.GetVisualDescendants().OfType<ProgressBar>().Count() < 3)
                {
                    await Task.Delay(25, timeout.Token);
                }
                var meters = panel.GetVisualDescendants().OfType<ProgressBar>().ToArray();
                Assert.AreEqual(100d * 7850 / 8192, meters[0].Value, 0.1);
                Assert.AreEqual(92, meters[1].Value, 0.1);
                Assert.AreEqual(81, meters[2].Value, 0.1);
                Assert.IsTrue(panel.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text?.Contains("8% left") == true));
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
