using Avalonia.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BrandingTests
{
    [TestMethod]
    public async Task MainAndSecondaryWindowsShareTheApplicationIcon()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(VerifyWindowIconsAsync, timeout.Token);
    }

    private static Task<bool> VerifyWindowIconsAsync()
    {
        var directory = Directory.CreateTempSubdirectory("parley-branding-");
        var main = new MainWindow(directory.FullName, preview: true) { StartScreen = "empty" };
        var context = new TranscriptContext(null);
        Func<IReadOnlyList<AgentNode>> nodes = () => [];
        var graph = new AgentGraphWindow(nodes, context);
        main.Show();
        try
        {
            graph.Show(main);
            Assert.IsNotNull(main.Icon);
            Assert.AreSame(main.Icon, graph.Icon);
        }
        finally
        {
            graph.Close();
            main.Close();
        }
        return Task.FromResult(true);
    }
}
