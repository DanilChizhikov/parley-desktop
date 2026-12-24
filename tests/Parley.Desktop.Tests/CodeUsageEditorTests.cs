using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Parley.Desktop.Chat;
using Parley.Desktop.Files;
using Parley.Desktop.Files.Usages;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
[DoNotParallelize]
public sealed class CodeUsageEditorTests
{
    [TestMethod]
    public async Task RendersCodeLensWithoutChangingTextAndNavigatesToAnotherFile()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            const string first = "public class A\n{\n    public void Run() {}\n}";
            const string second = "class B\n{\n    void Use(A a) { a.Run(); }\n}";
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "A.cs"), first, token);
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "B.cs"), second, token);
            using var browser = new FileBrowser();
            var window = new Window { Content = browser, Width = 900, Height = 620 };
            window.Show();
            try
            {
                browser.SetRoot(folder.Path, "Usage Test");
                var link = new ChatFileLink("A.cs", 0);
                Assert.IsTrue(await browser.OpenReferenceAsync(link, window));
                var editor = browser.FindControl<TextEditor>("Editor")!;
                var view = editor.TextArea.TextView;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    window.UpdateLayout();
                    var line = view.GetVisualLine(3);
                    if (line is not null && line.Height >= view.DefaultLineHeight + CodeLensRenderer.LensHeight - 1)
                    {
                        break;
                    }

                    await Task.Delay(30, token);
                }

                Assert.AreEqual(first, editor.Text);
                Assert.AreEqual(4, editor.Document.LineCount);
                var methodOffset = first.IndexOf("Run", StringComparison.Ordinal);
                editor.CaretOffset = methodOffset;
                var find = browser.FindControl<Button>("FindUsagesButton")!;
                find.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var panel = browser.FindControl<UsageResultsPanel>("UsageResults")!;
                Assert.IsTrue(panel.IsVisible);
                await Task.Yield();
                window.UpdateLayout();
                var list = panel.GetVisualDescendants().OfType<ListBox>().Single();
                Assert.HasCount(2, list.Items);
                list.SelectedIndex = 1;
                while (editor.Text != second || editor.SelectedText != "Run")
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Delay(30, token);
                }

                Assert.IsTrue(panel.IsVisible);
                Assert.HasCount(2, list.Items);
                Assert.AreEqual(second.IndexOf("Run", StringComparison.Ordinal), editor.SelectionStart);
                Assert.AreEqual(4, editor.Document.LineCount);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, token);
    }
}
