using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Files.Usages;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class UsageResultsPanelTests
{
    [TestMethod]
    public async Task MovingBetweenUsagesDoesNotRecreateResultRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            const string text = "class A { void Run() {} void Use() { Run(); Run(); Run(); } }";
            var source = new UsageSource("A.cs", text);
            var index = new CodeUsageAnalysis().Build([source], token);
            var symbol = index.Find(source.Path, text.IndexOf("Run", StringComparison.Ordinal));
            Assert.IsNotNull(symbol);
            var panel = new UsageResultsPanel();
            var window = new Window { Content = panel, Height = 300, Width = 700 };
            window.Show();
            try
            {
                panel.Begin(source.Path);
                panel.ShowSymbol(index, symbol);
                await Task.Yield();
                window.UpdateLayout();
                var list = panel.GetVisualDescendants().OfType<ListBox>().Single();
                var original = list.ItemsSource;
                var next = panel.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "›"));
                var locations = new List<UsageLocation>();
                panel.Navigate += locations.Add;
                next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.AreSame(original, list.ItemsSource);
                CollectionAssert.AreEqual(symbol.References.Take(2).ToArray(), locations.ToArray());
            }
            finally
            {
                window.Close();
            }

            return true;
        }, token);
    }
}
