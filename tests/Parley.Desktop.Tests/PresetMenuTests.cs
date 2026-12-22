using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Shell;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PresetMenuTests
{
    [TestMethod]
    public async Task AddPresetRemainsLastAfterSavingTheFirstPreset()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-presets-");
            var window = new MainWindow(directory.FullName, preview: true) { StartScenario = PreviewScenario.Empty };
            window.Show();
            try
            {
                var button = window.FindControl<Button>("PresetQuickButton")!;
                var menu = (MenuFlyout)button.Flyout!;
                while (!button.IsEffectivelyVisible || !button.IsEnabled || menu.Items.Count == 0)
                {
                    await Task.Delay(25, timeout.Token);
                }
                menu.ShowAt(button);
                Assert.AreEqual("No presets yet", ((MenuItem)menu.Items[0]!).Header);
                var add = (MenuItem)menu.Items[^1]!;
                Assert.AreEqual("Add preset…", add.Header);
                menu.Hide();
                var click = new RoutedEventArgs(MenuItem.ClickEvent);
                add.RaiseEvent(click);
                var dialogs = window.FindControl<DialogHost>("Dialogs")!;
                while (!dialogs.IsOpen)
                {
                    await Task.Delay(25, timeout.Token);
                }
                window.UpdateLayout();
                var fields = dialogs.GetVisualDescendants();
                fields.OfType<TextBox>().Single().Text = "Reviewer";
                var save = fields.OfType<Button>().Single(item => item.IsDefault);
                var submit = new RoutedEventArgs(Button.ClickEvent);
                save.RaiseEvent(submit);
                while (menu.Items.Count <= 3)
                {
                    await Task.Delay(25, timeout.Token);
                }
                Assert.AreEqual("Reviewer", ((MenuItem)menu.Items[0]!).Header);
                Assert.AreEqual("Add preset…", ((MenuItem)menu.Items[^1]!).Header);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
