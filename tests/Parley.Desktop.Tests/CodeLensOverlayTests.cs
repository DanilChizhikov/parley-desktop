using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CodeLensOverlayTests
{
    [TestMethod]
    public async Task VisibleEnumLensSitsAboveCodeAndReceivesRealPointerClick()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            const string first = "namespace Example;\n\npublic enum ActionKind\n{\n    Command,\n    TerminalInput,\n    FileWrite,\n}\n";
            const string second = "namespace Example;\nclass A { ActionKind Kind => ActionKind.Command; }";
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "ActionKind.cs"), first, token);
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "A.cs"), second, token);
            using var browser = new FileBrowser();
            var window = new Window { Content = browser, Width = 900, Height = 620 };
            window.Show();
            try
            {
                browser.SetRoot(folder.Path, "Lens overlay");
                var reference = new ChatFileLink("ActionKind.cs", 0);
                Assert.IsTrue(await browser.OpenReferenceAsync(reference, window));
                var editor = browser.FindControl<TextEditor>("Editor")!;
                var overlay = browser.FindControl<Canvas>("CodeLensLayer")!;
                var view = editor.TextArea.TextView;
                var caption = UiText.Format("CodeUsageOne", 1);
                var name = $"Command · {caption}";
                Button? lens = null;
                while (lens is null)
                {
                    token.ThrowIfCancellationRequested();
                    window.UpdateLayout();
                    lens = overlay.Children.OfType<Button>()
                        .FirstOrDefault(item => item.IsEffectivelyVisible && item.Bounds.Width > 0 &&
                            item.Bounds.Height > 0 && AutomationProperties.GetName(item) == name);
                    if (lens is null)
                    {
                        await Task.Delay(30, token);
                    }
                }

                Assert.AreEqual(caption, lens.Content);
                Assert.IsNotNull(lens.Foreground);
                var code = view.GetVisualLine(5)!;
                var top = code.GetTextLineVisualYPosition(code.TextLines[0], VisualYPosition.TextTop) - view.ScrollOffset.Y;
                var lensOrigin = lens.TranslatePoint(default, view);
                Assert.IsNotNull(lensOrigin);
                Assert.IsTrue(lensOrigin.Value.Y + lens.Bounds.Height <= top + 1);
                Assert.IsTrue(lensOrigin.Value.Y >= code.VisualTop - view.ScrollOffset.Y - 1);
                Assert.AreEqual(first, editor.Text);
                Assert.AreEqual(first.Count(character => character == '\n') + 1, editor.Document.LineCount);
                var point = lens.TranslatePoint(new Point(lens.Bounds.Width / 2, lens.Bounds.Height / 2), window);
                Assert.IsNotNull(point);
                window.MouseDown(point.Value, MouseButton.Left);
                window.MouseUp(point.Value, MouseButton.Left);
                var panel = browser.FindControl<UsageResultsPanel>("UsageResults")!;
                await Task.Yield();
                window.UpdateLayout();
                Assert.IsTrue(panel.IsVisible);
                var list = panel.GetVisualDescendants().OfType<ListBox>().Single();
                Assert.HasCount(2, list.Items);
                list.SelectedIndex = 1;
                while (editor.Text != second || editor.SelectedText != "Command")
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Delay(30, token);
                }

                Assert.IsTrue(panel.IsVisible);
                Assert.AreEqual(second.IndexOf("Command", StringComparison.Ordinal), editor.SelectionStart);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, token);
    }
}
