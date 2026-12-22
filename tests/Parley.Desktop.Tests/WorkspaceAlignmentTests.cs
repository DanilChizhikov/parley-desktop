using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorkspaceAlignmentTests
{
    [TestMethod]
    public async Task TabsAndAutoMergeShareTheirRowCenters()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-header-");
            var window = new MainWindow(directory.FullName, preview: true) { StartScenario = PreviewScenario.Empty, Width = 1550 };
            window.Show();
            try
            {
                var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
                var title = window.FindControl<TextBlock>("ProjectTitle")!;
                while (!title.IsEffectivelyVisible || !pane.IsEffectivelyVisible)
                {
                    await Task.Delay(25, timeout.Token);
                }
                pane.WorktreeBar.IsVisible = pane.AutoMergeOptions.IsVisible = true;
                pane.AutoMergePicker.ItemsSource = new[] { "Default (off)" };
                pane.AutoMergePicker.SelectedIndex = 0;
                window.UpdateLayout();
                var chat = window.FindControl<TextBlock>("ChatTabLabel")!;
                var files = window.FindControl<TextBlock>("FilesTabLabel")!;
                var location = window.FindControl<TextBlock>("ProjectLocation")!;
                VerifyAlignment(title, chat);
                VerifyAlignment(title, files);
                VerifyAlignment(title, location);
                var picker = pane.AutoMergePicker;
                var choice = picker.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Text == "Default (off)");
                var arrow = picker.GetVisualDescendants().OfType<PathIcon>().Single();
                VerifyAlignment(pane.AutoMergeLabel, choice);
                VerifyAlignment(pane.AutoMergeLabel, arrow);
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }

    private static void VerifyAlignment(Control anchor, Control target)
    {
        Assert.IsTrue(target.IsEffectivelyVisible, target.Name);
        var center = target.TranslatePoint(default, anchor)!.Value.Y + target.Bounds.Height / 2;
        Assert.AreEqual(anchor.Bounds.Height / 2, center, 0.5, target.Name);
    }
}
