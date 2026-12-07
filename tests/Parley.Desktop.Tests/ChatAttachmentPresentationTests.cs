using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatAttachmentPresentationTests
{
    [TestMethod]
    public void ReplayRestoresAttachmentOnlyMessageBeforeTheReply()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, string.Empty);
        byte[] thumbnail = [1, 2, 3];
        var image = new AttachmentPreview("capture.jpg", thumbnail);
        transcript.SetAttachments(id, [image]);
        var presentation = transcript.Presentation(id).Single();

        var replay = new ChatTranscript();
        var start = new SessionRecord("turn_started", id) { Prompt = string.Empty };
        var reply = new SessionRecord("text", id) { Text = "Reply" };
        replay.Restore(new SessionHistoryEntry(1, start));
        replay.Restore(new SessionHistoryEntry(2, reply));
        replay.Restore(new SessionHistoryEntry(3, presentation));

        Assert.HasCount(2, replay.Lines);
        Assert.AreEqual("SpeakerUser", replay.Lines[0].Label);
        var restored = replay.Lines[0].Attachments.Single();
        Assert.AreEqual("capture.jpg", restored.Name);
        CollectionAssert.AreEqual(thumbnail, restored.Thumbnail);
    }
}
