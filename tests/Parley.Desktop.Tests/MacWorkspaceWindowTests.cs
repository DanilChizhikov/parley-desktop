using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class MacWorkspaceWindowTests
{
    private const uint FullScreenPrimary = 1u << 7;
    private const uint FullScreenAllowsTiling = 1u << 11;
    private const uint ParticipatesInCycle = 1u << 5;
    private const uint Primary = 1u << 16;
    private const uint Auxiliary = 1u << 17;
    private const uint CanJoinAllApplications = 1u << 18;

    [TestMethod]
    public void MainWindowGetsExplicitStageManagerRoleWithoutLosingAvaloniaFullScreenBehavior()
    {
        var actual = MacWorkspaceWindow.WithPrimaryRole(FullScreenPrimary);
        Assert.AreEqual((nuint)(Primary | FullScreenPrimary), actual);
    }

    [TestMethod]
    [DataRow(Auxiliary)]
    [DataRow(CanJoinAllApplications)]
    [DataRow(Primary)]
    public void StageManagerRoleIsExclusiveAndUnrelatedBehaviorsArePreserved(uint role)
    {
        const uint unrelated = FullScreenPrimary | FullScreenAllowsTiling | ParticipatesInCycle;
        var actual = MacWorkspaceWindow.WithPrimaryRole(role | unrelated);

        Assert.AreEqual((nuint)(Primary | unrelated), actual);
        Assert.AreEqual(actual, MacWorkspaceWindow.WithPrimaryRole(actual));
    }

    [TestMethod]
    public async Task OpeningAndConfiguringAHeadlessWindowDoesNotAlterWindowState()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(VerifyHeadlessWindowAsync, timeout.Token);
    }

    private static Task<bool> VerifyHeadlessWindowAsync()
    {
        var directory = Directory.CreateTempSubdirectory("parley-stage-manager-");
        var window = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty" };
        window.Show();
        try
        {
            Assert.AreEqual(WindowState.Normal, window.WindowState);
            window.WindowState = WindowState.Minimized;
            MacWorkspaceWindow.Configure(window);
            Assert.AreEqual(WindowState.Minimized, window.WindowState);
            window.WindowState = WindowState.Normal;
            MacWorkspaceWindow.Configure(window);
            Assert.AreEqual(WindowState.Normal, window.WindowState);
        }
        finally
        {
            window.Close();
        }

        return Task.FromResult(true);
    }
}
