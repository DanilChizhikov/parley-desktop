using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Configuration;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class McpImportDialogTests
{
    [TestMethod]
    public async Task ChangingDestinationRechecksConflictsAndValidatesRenames()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyAsync(CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("parley-import-");
        var window = new MainWindow(folder.FullName, preview: true) { StartScreen = "empty" };
        window.Show();
        try
        {
            var file = Path.Combine(folder.FullName, ".claude.json");
            const string json = """{"mcpServers":{"docs":{"command":"node","env":{"API_KEY":"secret-content"}}}}""";
            await File.WriteAllTextAsync(file, json, token);
            var global = Path.Combine(folder.FullName, ".parley");
            var root = Path.Combine(folder.FullName, "project");
            var dialog = new McpImportDialog(root, global, (json, """{"mcpServers":{}}"""));
            var result = dialog.ShowDialog(window);
            window.UpdateLayout();

            Button Find(string caption) => dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption));
            void Click(Button button)
            {
                var click = new RoutedEventArgs(Button.ClickEvent);
                button.RaiseEvent(click);
                window.UpdateLayout();
            }

            var source = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(ToolTip.GetTip(button), file));
            Click(source);
            while (!dialog.GetVisualDescendants().OfType<CheckBox>().Any())
            {
                await Task.Delay(20, token);
                window.UpdateLayout();
            }

            Assert.IsFalse(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("secret-content") == true));
            Click(Find("Next"));
            Assert.IsFalse(Find("Import 0 servers").IsEnabled);
            Click(Find("Current project"));
            Assert.IsTrue(Find("Import 1 server").IsEnabled);
            Click(Find("Global"));
            var conflicts = dialog.GetVisualDescendants().OfType<ComboBox>().Single();
            conflicts.SelectedIndex = 1;
            window.UpdateLayout();
            var rename = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Text == "docs-2");
            rename.Text = "docs";
            await Task.Delay(50, token);
            Assert.IsFalse(Find("Import 1 server").IsEnabled);
            rename.Text = "local-docs";
            await Task.Delay(50, token);
            Click(Find("Import 1 server"));
            var import = await result.WaitAsync(token);
            Assert.IsNotNull(import);
            Assert.IsFalse(import.Project);
            Assert.AreEqual("local-docs", import.Servers.Single().Name);
        }
        finally
        {
            window.Close();
        }

        return true;
    }
}
