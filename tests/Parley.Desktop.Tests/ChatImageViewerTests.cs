using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Blocks;
using Parley.Desktop.Shell;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatImageViewerTests
{
    [TestMethod]
    public async Task PreviewImagesOpenIndividuallyAndEscapeClosesTheViewer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await DialogTests.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parley-images-");
            var window = new MainWindow(directory.FullName, preview: true) { StartScenario = PreviewScenario.Images };
            window.Show();
            try
            {
                Button[] cards;
                do
                {
                    await Task.Delay(30, timeout.Token);
                    cards = window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("chat-image-card")).ToArray();
                }
                while (cards.Length < 3);

                var galleries = window.GetVisualDescendants().OfType<ImageGalleryBlock>().ToArray();
                Assert.HasCount(1, galleries);
                Assert.HasCount(2, galleries[0].GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("chat-image-card")).ToArray());
                var host = window.FindControl<DialogHost>("Dialogs")!;
                for (var index = 0; index < cards.Length; index++)
                {
                    cards[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    while (!host.IsOpen)
                    {
                        await Task.Delay(20, timeout.Token);
                    }
                    var viewer = host.GetVisualDescendants().OfType<ImageViewerDialog>().Single();
                    Assert.AreEqual(UiText.Format("ChatOpenImage", viewer.Title), AutomationProperties.GetName(cards[index]));
                    Button? actual;
                    do
                    {
                        await Task.Delay(20, timeout.Token);
                        actual = viewer.GetLogicalDescendants().OfType<Button>().FirstOrDefault(button => Equals(button.Content, UiText.Get("ChatImageActualSize")));
                    }
                    while (actual is null);
                    actual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.IsTrue(actual.Classes.Contains("primary"));
                    window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                    Assert.IsFalse(host.IsOpen);
                }
                return true;
            }
            finally
            {
                window.Close();
            }
        }, timeout.Token);
    }
}
