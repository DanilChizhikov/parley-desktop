using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Files;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CodeLensCaretTests
{
    [TestMethod]
    public async Task CaretLayerExcludesLensSpaceAndRestoresOrdinaryEditorRows()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            const string source = "public enum ActionKind\n{\n    FileWrite,\n    TerminalInput,\n}\n";
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "ActionKind.cs"), source, token);
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "Notes.txt"), "ordinary text", token);
            using var browser = new FileBrowser();
            var window = new Window { Content = browser, Width = 900, Height = 620 };
            window.Show();
            try
            {
                browser.SetRoot(folder.Path, "Caret test");
                var link = new ChatFileLink("ActionKind.cs", 0);
                Assert.IsTrue(await browser.OpenReferenceAsync(link, window));
                var editor = browser.FindControl<TextEditor>("Editor")!;
                var view = editor.TextArea.TextView;
                var caret = view.Layers.Single(layer => layer.GetType().Name == "CaretLayer");
                while (caret.Clip is null)
                {
                    token.ThrowIfCancellationRequested();
                    window.UpdateLayout();
                    await Task.Delay(30, token);
                }

                var clip = (GeometryGroup)caret.Clip;
                var bands = clip.Children.Cast<RectangleGeometry>().Select(geometry => geometry.Rect).ToArray();
                editor.CaretOffset = source.IndexOf("FileWrite", StringComparison.Ordinal) + "FileWrite,".Length;
                editor.TextArea.Focus();
                var fullCaret = editor.TextArea.Caret.CalculateCaretRectangle();
                var scroll = view.ScrollOffset.Y;
                var visibleHeight = bands.Sum(band => Math.Max(0, Math.Min(band.Bottom, fullCaret.Bottom - scroll) - Math.Max(band.Top, fullCaret.Top - scroll)));
                Assert.IsTrue(fullCaret.Height > view.DefaultLineHeight + 8);
                Assert.AreEqual(view.DefaultLineHeight, visibleHeight, 1);
                var ordinary = view.GetVisualLine(2)!;
                var ordinaryY = ordinary.VisualTop + ordinary.Height / 2 - scroll;
                Assert.IsTrue(bands.Any(band => band.Top <= ordinaryY && band.Bottom >= ordinaryY));

                var plain = new ChatFileLink("Notes.txt", 0);
                Assert.IsTrue(await browser.OpenReferenceAsync(plain, window));
                while (caret.Clip is not null)
                {
                    token.ThrowIfCancellationRequested();
                    window.UpdateLayout();
                    await Task.Delay(30, token);
                }

                Assert.AreEqual("ordinary text", editor.Text);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, token);
    }
}
