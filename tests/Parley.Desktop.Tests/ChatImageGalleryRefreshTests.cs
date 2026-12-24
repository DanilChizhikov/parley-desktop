using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Blocks;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatImageGalleryRefreshTests
{
    [TestMethod]
    public async Task AddingImageKeepsExistingPreviewAndLoadsOnlyVisibleContent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            var store = new ChatImageStore(Path.Combine(folder.Path, "images"));
            var bytes = PreviewBackend.PreviewImage("AppIcon.png");
            var attachment = new AttachmentPreview("one.png") { ImageData = bytes, Origin = "Screenshot" };
            var first = await store.SaveAsync(attachment, token);
            var second = first with { Name = "two.png" };
            var line = new ChatLine("SpeakerImages") { Attachments = [first] };
            var gallery = new ImageGalleryBlock(line);
            var window = new Window { Content = gallery, Width = 500, Height = 350 };
            window.Show();
            try
            {
                Button? initial;
                do
                {
                    await Task.Delay(20, token);
                    initial = gallery.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Classes.Contains("chat-image-card"));
                }
                while (initial is null);
                line.Attachments = [first, second];
                gallery.Refresh();
                Button[] cards;
                do
                {
                    await Task.Delay(20, token);
                    cards = gallery.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("chat-image-card")).ToArray();
                }
                while (cards.Length < 2);
                Assert.AreSame(initial, cards[0]);
                while (!cards[0].GetVisualDescendants().OfType<Image>().Any(image => image.Source is not null))
                {
                    await Task.Delay(20, token);
                }
                return true;
            }
            finally
            {
                window.Close();
            }
        }, token);
    }
}
