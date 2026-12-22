using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Files;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FileGutterTests
{
    [TestMethod]
    public async Task FileTextKeepsSpaceOnBothSidesOfTheLineSeparator()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(async () =>
        {
            using var browser = new FileBrowser();
            var editor = browser.FindControl<TextEditor>("Editor")!;
            editor.IsVisible = true;
            editor.Text = new string('W', 300);
            var window = new Window { Content = browser, Width = 700, Height = 500 };
            window.Show();
            try
            {
                await Task.Yield();
                window.UpdateLayout();
                var view = editor.TextArea.TextView;
                var margin = editor.TextArea.LeftMargins.OfType<LineNumberMargin>().Single();
                var separator = editor.TextArea.LeftMargins.OfType<Avalonia.Controls.Shapes.Line>().Single();
                var scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().First();
                for (var offset = 0; offset <= 210; offset += 210)
                {
                    scroll.Offset = new Vector(offset, 0);
                    window.UpdateLayout();
                    var separatorX = separator.TranslatePoint(default, margin)!.Value.X;
                    var textX = view.TranslatePoint(default, separator)!.Value.X;
                    Assert.AreEqual(6, separatorX - margin.Bounds.Width, 0.5);
                    Assert.AreEqual(8, textX - separator.Bounds.Width, 0.5);
                }
            }
            finally
            {
                window.Close();
            }
            return true;
        }, timeout.Token);
    }

    [TestMethod]
    public async Task LineNumbersStayVisibleDuringHorizontalScroll()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(async () =>
        {
            using var browser = new FileBrowser();
            var editor = browser.FindControl<TextEditor>("Editor")!;
            editor.IsVisible = true;
            var text = new string('W', 300);
            editor.Text = text;
            var line = new DiffLine(DiffLineKind.Context, text, 42, 42);
            var document = DiffDocument.From([line]);
            var diff = DiffView.Create(document, null);
            var content = new StackPanel { Children = { browser, diff } };
            var window = new Window { Content = content, Width = 700, Height = 500 };
            window.Show();
            try
            {
                await Task.Yield();
                window.UpdateLayout();
                var margin = editor.GetVisualDescendants().OfType<LineNumberMargin>().Single();
                var number = diff.GetVisualDescendants().OfType<TextBlock>().First(item => item.Text == "42");
                var relative = margin.TranslatePoint(default, editor)!.Value.X;
                var left = number.TranslatePoint(default, diff)!.Value.X;
                var fileScroll = editor.GetVisualDescendants().OfType<ScrollViewer>().First();
                var diffScroll = diff.GetVisualDescendants().OfType<ScrollViewer>().First();
                fileScroll.Offset = diffScroll.Offset = new Vector(210, 0);
                window.UpdateLayout();
                await Task.Yield();
                Assert.AreEqual(210, editor.HorizontalOffset, 1);
                Assert.AreEqual(210, diffScroll.Offset.X, 1);
                Assert.AreEqual(relative, margin.TranslatePoint(default, editor)!.Value.X, 1);
                Assert.AreEqual(left, number.TranslatePoint(default, diff)!.Value.X, 1);
            }
            finally
            {
                window.Close();
            }
            return true;
        }, timeout.Token);
    }
}
