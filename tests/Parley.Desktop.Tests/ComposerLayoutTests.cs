using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ComposerLayoutTests
{
    [TestMethod]
    public async Task CentersTheFirstLineAndFitsLongProviderNames()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(async () =>
        {
            var pane = new ChatPaneView();
            var profile = new BackendProfile(BackendKind.Claude) { Name = "Claude Code Development" };
            pane.ProviderPicker.ItemTemplate = ChatPaneView.ProviderTemplate;
            pane.ProviderPicker.ItemsSource = new[] { profile };
            pane.ProviderPicker.SelectedIndex = 0;
            pane.PromptInput.Watermark = "Message this project";
            pane.ShowModel(profile, "Opus", true);
            var window = new Window { Width = 900, Height = 600, Content = pane };
            window.Show();
            try
            {
                await Task.Yield();
                window.UpdateLayout();
                var label = pane.ProviderPicker.GetVisualDescendants().OfType<TextBlock>()
                    .Single(item => item.Text == profile.DisplayName && item.IsEffectivelyVisible);
                Assert.IsTrue(pane.ProviderPicker.Bounds.Width > 120);
                Assert.IsTrue(label.TranslatePoint(default, pane.ModelPicker)!.Value.X + label.Bounds.Width <= 1);
                var editor = pane.PromptInput;
                var view = editor.TextArea.TextView;
                var host = editor.GetVisualParent()!;
                var center = view.TranslatePoint(default, host)!.Value.Y + view.DefaultLineHeight / 2;
                Assert.AreEqual(22, center, 1);
                editor.Text = "First";
                window.UpdateLayout();
                Assert.AreEqual(center, view.TranslatePoint(default, host)!.Value.Y + view.DefaultLineHeight / 2, 1);
                editor.Text = "First\nSecond\nThird";
                window.UpdateLayout();
                Assert.IsTrue(editor.Bounds.Height > 44);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
