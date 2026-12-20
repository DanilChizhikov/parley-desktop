using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatComposerPreviewTests
{
    [TestMethod]
    public async Task CompactPickersKeepIconsCenteredAndUnclipped()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(VerifyCompactPickersAsync, timeout.Token);
    }

    private static async Task<bool> VerifyCompactPickersAsync()
    {
        var pane = new ChatPaneView();
        var profile = new BackendProfile(BackendKind.Claude) { Model = "opus" };
        pane.ProviderPicker.ItemsSource = new[] { profile };
        pane.ProviderPicker.SelectedIndex = 0;
        pane.ModePicker.ItemsSource = new[] { PermissionMode.Manual };
        pane.ModePicker.SelectedIndex = 0;
        pane.ShowModel(profile, "Opus", true);
        var window = new Window { Content = pane, Width = 360, Height = 500 };
        window.Show();
        try
        {
            int[] widths = [360, 465, 740, 360];
            for (var i = 0; i < widths.Length; i++)
            {
                window.Width = widths[i];
                await Task.Yield();
                window.UpdateLayout();
                Assert.AreEqual(pane.ProviderPicker.Bounds.Center.Y, pane.ModePicker.Bounds.Center.Y, 0.5);
                Assert.AreEqual(pane.ModelPicker.Bounds.Center.Y, pane.ModePicker.Bounds.Center.Y, 0.5);
                if (pane.ComposerCard.Bounds.Width < 510)
                {
                    VerifyCompactPicker<ProviderBadge>(pane.ProviderPicker);
                    VerifyCompactPicker<LineIcon>(pane.ModePicker);
                }
                if (pane.ComposerCard.Bounds.Width < 360)
                {
                    var icon = pane.FindControl<LineIcon>("ModelIcon")!;
                    Assert.IsTrue(icon.IsEffectivelyVisible);
                    var origin = icon.TranslatePoint(default, pane.ModelPicker)!.Value;
                    Assert.AreEqual(pane.ModelPicker.Bounds.Width / 2, origin.X + icon.Bounds.Width / 2, 0.5);
                    Assert.AreEqual(pane.ModelPicker.Bounds.Height / 2, origin.Y + icon.Bounds.Height / 2, 0.5);
                }
            }
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private static void VerifyCompactPicker<T>(ComboBox picker) where T : Control
    {
        var icon = picker.GetVisualDescendants().OfType<T>().Single(control => control.IsEffectivelyVisible);
        var presenter = icon.GetVisualAncestors().OfType<ContentControl>().First();
        var origin = icon.TranslatePoint(default, presenter)!.Value;
        Assert.IsTrue(origin.X >= 0 && origin.X + icon.Bounds.Width <= presenter.Bounds.Width);
        var arrow = picker.GetVisualDescendants().OfType<PathIcon>().Single(control => control.IsEffectivelyVisible);
        var left = icon.TranslatePoint(default, picker)!.Value.X;
        var right = arrow.TranslatePoint(default, picker)!.Value.X + arrow.Bounds.Width;
        Assert.AreEqual(picker.Bounds.Width / 2, (left + right) / 2, 0.5);
        Assert.AreEqual(picker.Bounds.Height / 2, icon.TranslatePoint(default, picker)!.Value.Y + icon.Bounds.Height / 2, 0.5);
    }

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
