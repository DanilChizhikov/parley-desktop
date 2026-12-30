using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PlanSidebarTests
{
    [TestMethod]
    [DataRow((int)PreviewScenario.Plan, (int)ChatDetailsSection.Plan, "Review the workspace")]
    [DataRow((int)PreviewScenario.Todos, (int)ChatDetailsSection.Todos, "Read the README")]
    public async Task ActualRightPaneDisplaysProviderProjection(int scenarioValue, int sectionValue, string expected)
    {
        var scenario = (PreviewScenario)scenarioValue;
        var section = (ChatDetailsSection)sectionValue;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("parley-desktop-plan-sidebar-");
            var window = new MainWindow(folder.FullName, preview: true) { StartScenario = scenario, StartDetails = section };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var panel = window.FindControl<StackPanel>("ChatDetailsContent")!;
                bool Found() => panel.GetVisualDescendants().OfType<TextBlock>().Any(item =>
                    item.Text?.Contains(expected, StringComparison.Ordinal) == true ||
                    item.Inlines?.OfType<Run>().Any(run => run.Text?.Contains(expected, StringComparison.Ordinal) == true) == true);
                while (!Found())
                    await Task.Delay(25, timeout.Token);
                Assert.IsTrue(Found());
                if (section == ChatDetailsSection.Todos)
                    Assert.IsTrue(panel.GetVisualDescendants().OfType<ProgressBar>().Any());
                return true;
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
        }, timeout.Token);
    }
}
