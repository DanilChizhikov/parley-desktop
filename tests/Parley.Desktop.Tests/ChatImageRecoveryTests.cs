using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using System.Text.Json;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatImageRecoveryTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC";

    [TestMethod]
    [DataRow(".image")]
    [DataRow(".jpg")]
    public async Task RepeatedImageRepairsDamagedStorage(string extension)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "images");
        var storage = new ChatImageStore(path);
        var bytes = Convert.FromBase64String(Png);
        var incoming = new AttachmentPreview("capture.png") { ImageData = bytes };
        var token = CancellationToken.None;
        var stored = await storage.SaveAsync(incoming, token);
        var thumbnail = await stored.LoadThumbnailAsync(token);
        Assert.IsNotNull(thumbnail);
        var damagedPath = Path.Combine(path, stored.AssetId + extension);
        var damaged = new byte[] { 0, 1, 2, 3 };
        await File.WriteAllBytesAsync(damagedPath, damaged, token);
        Assert.IsFalse(await storage.IsCompleteAsync(stored.AssetId!, token));
        var repaired = await storage.SaveAsync(incoming, token);

        Assert.AreEqual(stored.AssetId, repaired.AssetId);
        Assert.IsFalse(repaired.Unavailable);
        Assert.IsTrue(await storage.IsCompleteAsync(stored.AssetId!, token));
        CollectionAssert.AreEqual(bytes, await repaired.LoadOriginalAsync(token));
        CollectionAssert.AreEqual(thumbnail, await repaired.LoadThumbnailAsync(token));
    }

    [TestMethod]
    [DataRow(".image", false)]
    [DataRow(".jpg", false)]
    [DataRow(".image", true)]
    [DataRow(".jpg", true)]
    public async Task ReplayRetainsRecoveredImageWithoutWritingToPersistentStorage(string extension, bool missing)
    {
        using var directory = new TemporaryDirectory();
        var persistentPath = Path.Combine(directory.Path, "images");
        var legacyPath = Path.Combine(directory.Path, "legacy");
        var persistent = new ChatImageStore(persistentPath);
        var legacy = new ChatImageStore(legacyPath);
        var preparation = new ChatImagePreparation(persistent, () => legacy);
        var bytes = Convert.FromBase64String(Png);
        var incoming = new AttachmentPreview("capture.png") { ImageData = bytes, Origin = "Screenshot" };
        var token = CancellationToken.None;
        var stored = await persistent.SaveAsync(incoming, token);
        var damagedPath = Path.Combine(persistentPath, stored.AssetId + extension);
        var damaged = new byte[] { 0, 1, 2, 3 };
        if (missing)
        {
            File.Delete(damagedPath);
        }
        else
        {
            await File.WriteAllBytesAsync(damagedPath, damaged, token);
        }

        var turn = Guid.NewGuid();
        const string callId = "screen";
        var transcript = new ChatTranscript();
        var start = new SessionRecord("turn_started", turn) { Prompt = "Capture" };
        var tool = new SessionRecord("tool_started", turn) { CallId = callId, Tool = "Screenshot", ArgumentsJson = "{}" };
        transcript.Restore(new SessionHistoryEntry(1, start));
        transcript.Restore(new SessionHistoryEntry(2, tool));
        var content = JsonSerializer.Serialize(new[] { new { type = "image", mimeType = "image/png", data = Png } });
        var completed = new ToolCompleted(callId, content);
        var details = ("Screenshot", "{}");
        var presented = await preparation.PrepareToolAsync(details, completed, (null, token));
        var result = new SessionRecord("tool_completed", turn) { CallId = callId, Result = content };
        transcript.Restore(new SessionHistoryEntry(3, result), presented);
        var notice = new SessionRecord("notice", turn)
        {
            Code = "desktop_tool_images", CallId = callId, Text = JsonSerializer.Serialize(new[] { stored }),
        };
        var restored = await preparation.RestoreAsync(notice, token);
        Assert.AreSame(persistent, restored.Single().Storage);
        transcript.Restore(new SessionHistoryEntry(4, notice), restored: restored);

        var gallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
        var recovered = gallery.Attachments.Single();
        Assert.AreEqual(stored.AssetId, recovered.AssetId);
        Assert.AreEqual(stored.Name, recovered.Name);
        Assert.AreSame(legacy, recovered.Storage);
        Assert.IsFalse(recovered.Unavailable);
        CollectionAssert.AreEqual(bytes, await recovered.LoadOriginalAsync(token));
        Assert.IsNotNull(await recovered.LoadThumbnailAsync(token));
        if (missing)
        {
            Assert.IsFalse(File.Exists(damagedPath));
        }
        else
        {
            CollectionAssert.AreEqual(damaged, await File.ReadAllBytesAsync(damagedPath, token));
        }
    }
}
