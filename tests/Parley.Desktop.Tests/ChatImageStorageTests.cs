using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;
using System.Text.Json;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatImageStorageTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC";

    [TestMethod]
    public async Task RejectsTraversalAndAbsoluteFilesOutsideTheWorktree()
    {
        using var folder = new TemporaryDirectory();
        var project = Path.Combine(folder.Path, "project");
        Directory.CreateDirectory(project);
        var outside = Path.Combine(folder.Path, "outside.png");
        var bytes = Convert.FromBase64String(Png);
        await File.WriteAllBytesAsync(outside, bytes);
        var traversal = Path.Combine("..", "outside.png");
        Assert.IsNull(await ChatImageCapture.ReadAsync(outside, project, CancellationToken.None));
        Assert.IsNull(await ChatImageCapture.ReadAsync(traversal, project, CancellationToken.None));
        var inside = Path.Combine(project, "inside.png");
        await File.WriteAllBytesAsync(inside, bytes);
        Assert.IsNotNull(await ChatImageCapture.ReadAsync(inside, project, CancellationToken.None));
    }

    [TestMethod]
    public async Task StoresOnlyReferenceInTranscriptAndLoadsOriginalOnDemand()
    {
        using var folder = new TemporaryDirectory();
        var path = Path.Combine(folder.Path, "images");
        var store = new ChatImageStore(path);
        var bytes = Convert.FromBase64String(Png);
        var original = new AttachmentPreview("capture.png") { ImageData = bytes, Origin = "Screenshot" };
        var stored = await store.SaveAsync(original, CancellationToken.None);
        Assert.IsNull(stored.ImageData);
        Assert.IsNull(stored.Thumbnail);
        Assert.IsTrue(stored.HasOriginal);
        Assert.IsNotNull(stored.AssetId);
        var json = JsonSerializer.Serialize(stored);
        Assert.IsFalse(json.Contains(Png, StringComparison.Ordinal));
        var replay = JsonSerializer.Deserialize<AttachmentPreview>(json)! with { Storage = store };
        CollectionAssert.AreEqual(bytes, await replay.LoadOriginalAsync(CancellationToken.None));
        Assert.IsNotNull(await replay.LoadThumbnailAsync(CancellationToken.None));
        var malicious = replay with { AssetId = "../outside" };
        Assert.IsNull(await malicious.LoadOriginalAsync(CancellationToken.None));
    }

    [TestMethod]
    public async Task RejectsCorruptImageEvenIfItsHeaderHasDimensions()
    {
        using var folder = new TemporaryDirectory();
        var store = new ChatImageStore(Path.Combine(folder.Path, "images"));
        var bytes = Convert.FromBase64String(Png)[..36];
        var original = new AttachmentPreview("damaged.png") { ImageData = bytes, Origin = "Screenshot" };
        var stored = await store.SaveAsync(original, CancellationToken.None);
        Assert.IsTrue(stored.Unavailable);
        Assert.IsNull(stored.AssetId);
        Assert.IsNull(stored.ImageData);
    }

    [TestMethod]
    public async Task CopiesAndDeletesOnlyTheSessionImageStoreWithHistory()
    {
        using var folder = new TemporaryDirectory();
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.OpenAi);
        var token = CancellationToken.None;
        var source = await persistence.CreateAsync(profile, token, (null, false, true));
        var target = await persistence.CreateAsync(profile, token, (null, false, true));
        var bytes = Convert.FromBase64String(Png);
        var original = new AttachmentPreview("capture.png") { ImageData = bytes, Origin = "Screenshot" };
        var sourceStore = persistence.Images(source.Id);
        var image = await sourceStore.SaveAsync(original, token);
        var payload = JsonSerializer.Serialize(new[] { image });
        var record = new SessionRecord("notice", Guid.NewGuid()) { Code = "desktop_tool_images", CallId = "screen", Text = payload };
        var records = new FileSessionStore(folder.Path, DesktopFileSystem.Instance);
        await records.AppendAsync(source.Id, record, token);
        await persistence.CopyHistoryAsync(source, target, token);
        var copied = image with { Storage = persistence.Images(target.Id) };
        CollectionAssert.AreEqual(bytes, await copied.LoadOriginalAsync(token));
        await persistence.DeleteHistoryAsync(source, () => Task.CompletedTask, token);
        Assert.IsNull(await image.LoadOriginalAsync(token));
        CollectionAssert.AreEqual(bytes, await copied.LoadOriginalAsync(token));
    }
}
