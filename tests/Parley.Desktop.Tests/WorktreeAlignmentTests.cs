using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorktreeAlignmentTests
{
    [TestMethod]
    public async Task WorktreeBoxAndLabelAlignWithComposerActions()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(async () =>
        {
            var pane = new ChatPaneView();
            pane.UseWorktree.IsVisible = true;
            var window = new Window { Width = 920, Height = 600, Content = pane };
            window.Show();
            try
            {
                await Task.Yield();
                window.UpdateLayout();
                var parts = pane.UseWorktree.GetVisualDescendants().OfType<Control>();
                var box = parts.Single(item => item.Name == "NormalRectangle");
                var label = parts.Single(item => item.Name == "PART_ContentPresenter");
                Control[] controls = [box, label, pane.ComposerOptionsButton, pane.SendButton];
                for (var index = 0; index < controls.Length; index++)
                {
                    var control = controls[index];
                    var center = control.TranslatePoint(default, pane.ModePicker)!.Value.Y + control.Bounds.Height / 2;
                    Assert.AreEqual(pane.ModePicker.Bounds.Height / 2, center, 0.5, control.Name);
                }
            }
            finally
            {
                window.Close();
            }
            return true;
        }, timeout.Token);
    }
}
