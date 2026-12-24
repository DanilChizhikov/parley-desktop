using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatImageGalleryTests
{
    private const string ImageResult = """[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}}]""";

    [TestMethod]
    public void GroupsImagesFromMultipleCallsInOneTurnAndKeepsOtherTurnsSeparate()
    {
        var transcript = new ChatTranscript();
        var first = Guid.NewGuid();
        transcript.BeginTurn(first, "Check both screenshots");
        AddTool(transcript, first, "one");
        AddTool(transcript, first, "two");
        var firstGallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.HasCount(2, firstGallery.Attachments);
        Assert.AreEqual(first, firstGallery.TurnId);
        Assert.IsNotNull(firstGallery.Attachments[0].ImageData);
        var second = Guid.NewGuid();
        transcript.BeginTurn(second, "One more");
        AddTool(transcript, second, "three");
        var galleries = transcript.Lines.Where(line => line.Label == "SpeakerImages").ToArray();
        Assert.HasCount(2, galleries);
        Assert.HasCount(1, galleries[1].Attachments);
    }

    [TestMethod]
    public void RestoresToolImagesWithoutDuplicatingTheGallery()
    {
        var transcript = new ChatTranscript();
        var turn = Guid.NewGuid();
        var records = new SessionRecord[]
        {
            new("turn_started", turn) { Prompt = "Inspect" },
            new("tool_started", turn) { CallId = "one", Tool = "Read", ArgumentsJson = "{}" },
            new("tool_completed", turn) { CallId = "one", Result = ImageResult },
            new("tool_started", turn) { CallId = "two", Tool = "Screenshot", ArgumentsJson = "{}" },
            new("tool_completed", turn) { CallId = "two", Result = ImageResult },
        };
        for (var index = 0; index < records.Length; index++)
        {
            var entry = new SessionHistoryEntry(index + 1, records[index]);
            transcript.Restore(entry);
        }
        var gallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.HasCount(2, gallery.Attachments);
    }

    [TestMethod]
    public void PreservesOriginalUserImageAcrossHistoryReplay()
    {
        var transcript = new ChatTranscript();
        var turn = Guid.NewGuid();
        var bytes = Convert.FromBase64String("iVBORw0KGgo=");
        var attachment = new AttachmentPreview("reference.png") { ImageData = bytes };
        transcript.BeginTurn(turn, "Reference");
        transcript.SetAttachments(turn, [attachment]);
        var presentation = transcript.Presentation(turn).Single();
        var replay = new ChatTranscript();
        replay.BeginTurn(turn, "Reference");
        replay.Restore(new SessionHistoryEntry(1, presentation));
        CollectionAssert.AreEqual(bytes, replay.Lines.Single().Attachments.Single().ImageData);
    }

    [TestMethod]
    public void ParsesCodexImageContentAndDoesNotFetchRemoteImageUrls()
    {
        const string content = """{"contentItems":[{"type":"inputText","text":"Screenshot"},{"type":"inputImage","imageUrl":"data:image/png;base64,iVBORw0KGgo="},{"type":"inputImage","imageUrl":"https://example.invalid/image.png"}]}""";
        var result = ToolResultContent.Parse(content);
        Assert.AreEqual("Screenshot", result.Text);
        Assert.AreEqual(("image/png", "iVBORw0KGgo="), result.Images.Single());
    }

    [TestMethod]
    public void CapturedPathImageReplacesPlaceholderAndSurvivesReplayWithoutReadingFileAgain()
    {
        var turn = Guid.NewGuid();
        var start = new SessionRecord("turn_started", turn) { Prompt = "Read it" };
        var tool = new SessionRecord("tool_started", turn) { CallId = "view", Tool = "ViewImage", ArgumentsJson = """{"path":"missing.png"}""" };
        var result = new SessionRecord("tool_completed", turn) { CallId = "view", Result = "completed" };
        var transcript = new ChatTranscript();
        transcript.Restore(new SessionHistoryEntry(1, start));
        transcript.Restore(new SessionHistoryEntry(2, tool));
        transcript.Restore(new SessionHistoryEntry(3, result));
        var gallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.IsNull(gallery.Attachments.Single().ImageData);
        var bytes = Convert.FromBase64String("iVBORw0KGgo=");
        var captured = new AttachmentPreview("missing.png") { ImageData = bytes, Origin = "Read" };
        transcript.CaptureImage(turn, "view", captured);
        Assert.HasCount(1, gallery.Attachments);
        CollectionAssert.AreEqual(bytes, gallery.Attachments.Single().ImageData);
        var record = transcript.Presentation(turn).Single(item => item.Code == "desktop_captured_image");
        var replay = new ChatTranscript();
        replay.Restore(new SessionHistoryEntry(1, start));
        replay.Restore(new SessionHistoryEntry(2, tool));
        replay.Restore(new SessionHistoryEntry(3, result));
        replay.Restore(new SessionHistoryEntry(4, record));
        var restored = replay.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.HasCount(1, restored.Attachments);
        CollectionAssert.AreEqual(bytes, restored.Attachments.Single().ImageData);
    }

    [TestMethod]
    public void RestoringNestedToolParentsReindexesTheGallery()
    {
        var transcript = new ChatTranscript();
        var turn = Guid.NewGuid();
        transcript.BeginTurn(turn, "Read");
        transcript.Restore(new SessionHistoryEntry(1, new SessionRecord("tool_started", turn) { CallId = "parent", Tool = "Task", ArgumentsJson = "{}" }));
        AddTool(transcript, turn, "child");
        var parents = new SessionRecord("notice", turn) { Code = "desktop_tool_parents", Text = """{"child":"parent"}""" };
        transcript.Restore(new SessionHistoryEntry(2, parents));
        AddTool(transcript, turn, "second");
        var gallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.HasCount(2, gallery.Attachments);
    }

    [TestMethod]
    public async Task CapturesSuccessfulScreenshotPathWithoutReopeningTheFileOnReplay()
    {
        var directory = Directory.CreateTempSubdirectory("parley-image-capture-");
        try
        {
            const string name = "capture.png";
            var source = Path.Combine(directory.FullName, name);
            var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC");
            await File.WriteAllBytesAsync(source, bytes);
            var turn = Guid.NewGuid();
            var transcript = new ChatTranscript();
            transcript.BeginTurn(turn, "Capture");
            var call = new ToolCall("screen", "mcp__browser__screenshot", "{}");
            transcript.Publish(new BackendEventReceived(turn, new ToolStarted(call)));
            var completed = new ToolCompleted("screen", """{"path":"capture.png"}""");
            var path = transcript.ImageCapturePath(turn, completed);
            Assert.AreEqual(name, path);
            var failed = new ToolCompleted("screen", """{"path":"capture.png"}""", true);
            Assert.IsNull(transcript.ImageCapturePath(turn, failed));
            var captured = await ChatImageCapture.ReadAsync(path!, directory.FullName, CancellationToken.None);
            Assert.IsNotNull(captured);
            transcript.Publish(new BackendEventReceived(turn, completed));
            transcript.CaptureImage(turn, "screen", captured);
            File.Delete(source);
            var gallery = transcript.Lines.Single(line => line.Label == "SpeakerImages");
            CollectionAssert.AreEqual(bytes, gallery.Attachments.Single().ImageData);
            Assert.IsNotNull(transcript.Presentation(turn).Single(item => item.Code == "desktop_captured_image"));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static void AddTool(ChatTranscript transcript, Guid turn, string id)
    {
        var call = new ToolCall(id, "Screenshot", "{}");
        var started = new ToolStarted(call);
        var result = new ToolCompleted(id, ImageResult);
        transcript.Publish(new BackendEventReceived(turn, started));
        transcript.Publish(new BackendEventReceived(turn, result));
    }
}
