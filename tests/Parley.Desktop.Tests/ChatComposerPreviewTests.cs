using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatComposerPreviewTests
{
    [TestMethod]
    [DataRow((int)DesktopTheme.Dark, false)]
    [DataRow((int)DesktopTheme.Light, false)]
    [DataRow((int)DesktopTheme.Dracula, false)]
    [DataRow((int)DesktopTheme.Dark, true)]
    [DataRow((int)DesktopTheme.Light, true)]
    [DataRow((int)DesktopTheme.Dracula, true)]
    public async Task EditorAndToolbarRemainUsableAcrossWindowSizes(int theme, bool split)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Func<Task<bool>> verify = () => VerifyAsync((DesktopTheme)theme, split, timeout.Token);
        await DialogTests.RunAsync(verify, timeout.Token);
    }

    private static async Task<bool> VerifyAsync(DesktopTheme theme, bool split, CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("parley-preview-chat-");
        var window = new MainWindow(folder.FullName, preview: true)
        {
            StartTheme = theme, StartScenario = PreviewScenario.Permission, StartSplit = split,
            Width = 1240, Height = 800
        };
        window.Show();
        try
        {
            var pane = window.FindControl<ChatPaneView>("ActiveChatPane")!;
            while (!pane.PromptInput.IsEnabled || !pane.InteractionCard.IsVisible ||
                split && !window.GetVisualDescendants().OfType<SplitChatPane>().Any())
            {
                await Task.Delay(25, token);
            }
            const string draft = "**Bold** and [link](https://example.org)\n\n```cs\nvar value = 42;\n```";
            pane.PromptInput.Text = draft;
            pane.PromptInput.Focus();
            await Task.Delay(200, token);
            VerifyLayout(window, pane);
            window.Width = 760;
            window.Height = 520;
            await Task.Delay(200, token);
            VerifyLayout(window, pane);
            Assert.AreEqual(draft, pane.PromptInput.Text);
            Assert.IsTrue(pane.PromptInput.TextArea.IsFocused);
            Assert.IsFalse(pane.FindControl<StackPanel>("Waiting")!.IsVisible);
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static void VerifyLayout(MainWindow window, ChatPaneView pane)
    {
        var files = window.FindControl<TabItem>("FilesTab")!;
        var title = window.FindControl<TextBlock>("ProjectTitle")!;
        var right = new Point(files.Bounds.Width, 0);
        var gap = -files.TranslatePoint(right, title)!.Value.X;
        Assert.AreEqual(12, gap, 1, $"Files gap {gap}");
        var buttons = new Control[] { pane.AttachButton, pane.ProviderPicker, pane.ModelPicker, pane.ModePicker, pane.SendButton };
        var previous = 0d;
        for (var index = 0; index < buttons.Length; index++)
        {
            var button = buttons[index];
            var left = button.TranslatePoint(default, pane)!.Value.X;
            var edge = left + button.Bounds.Width;
            Assert.IsTrue(button.IsEffectivelyVisible && button.Bounds.Width >= 20 && left >= previous - 1 &&
                edge <= pane.Bounds.Width, $"{button.Name} {left}..{edge}, previous {previous}, pane {pane.Bounds.Width}");
            previous = edge;
        }
        var settings = window.FindControl<Button>("PreferencesButton")!;
        var rail = window.FindControl<Button>("PreferencesRailButton")!;
        Assert.AreNotEqual(settings.IsEffectivelyVisible, rail.IsEffectivelyVisible);
    }
}
