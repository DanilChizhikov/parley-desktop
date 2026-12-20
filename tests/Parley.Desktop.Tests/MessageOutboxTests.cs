using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class MessageOutboxTests
{
    [TestMethod]
    public void UnconfirmedMessagesRetainAttachmentsUntilManualRetry()
    {
        var profile = new BackendProfile(BackendKind.Claude);
        var file = new ChatAttachment("guide.md", "details", null);
        var submission = new ChatSubmission("read", profile, PermissionMode.Manual) { Attachments = [file] };
        var message = new PendingMessage(submission, null) { Unconfirmed = true };
        var box = new MessageOutbox();
        box.Items.Add(message);
        box.ClearQueue();
        Assert.IsNull(box.TakeNext());
        Assert.AreSame(file, box.Items.Single().Submission.Attachments.Single());
    }

    [TestMethod]
    public void ReplaySkipsUndeliveredPromptsAndKeepsAttachmentsOnTheirOwnRows()
    {
        var id = Guid.NewGuid();
        var failed = new SessionRecord("turn_started", Guid.NewGuid()) { Prompt = "failed", Code = TurnInput.PendingNotice };
        var end = new SessionRecord("turn_finished", failed.TurnId) { Status = nameof(TurnStatus.Failed) };
        var start = new SessionRecord("turn_started", id) { Prompt = "first", Code = TurnInput.PendingNotice };
        var accepted = new SessionRecord("notice", id) { Code = TurnInput.AcceptedNotice };
        var input = new SessionRecord("notice", id) { Code = TurnInput.Notice, Text = "second" };
        var live = new ChatTranscript();
        var first = new AttachmentPreview("first.txt");
        var second = new AttachmentPreview("second.txt");
        live.BeginPending(id, "first", [first]);
        Assert.IsEmpty(live.Lines);
        live.AcceptPrompt();
        live.AddInput("second", [second]);
        var replay = new ChatTranscript();
        SessionRecord[] records = [failed, end, start, accepted, input, .. live.Presentation(id)];
        for (var i = 0; i < records.Length; i++)
        {
            var entry = new SessionHistoryEntry(i + 1, records[i]);
            replay.Restore(entry);
        }
        Assert.HasCount(2, replay.Lines);
        Assert.AreEqual("first", replay.Lines[0].Content.ToString());
        Assert.AreEqual(first, replay.Lines[0].Attachments.Single());
        Assert.AreEqual("second", replay.Lines[1].Content.ToString());
        Assert.AreEqual(second, replay.Lines[1].Attachments.Single());
    }

    [TestMethod]
    public void FailedMessagesWaitForManualRetryAndDuplicatesAreIndependent()
    {
        var box = new MessageOutbox();
        var profile = new BackendProfile(BackendKind.Claude);
        var message = new ChatSubmission("hello", profile, PermissionMode.Manual);
        var failed = new PendingMessage(message, null) { Failed = true };
        var first = new PendingMessage(message, null);
        var second = new PendingMessage(message, null);
        box.Items.AddRange([failed, first, second]);
        Assert.AreSame(first, box.TakeNext());
        Assert.AreEqual(1, box.Queued);
        box.ClearQueue();
        Assert.IsNull(box.TakeNext());
        Assert.AreSame(failed, box.Items.Single());
    }

    [TestMethod]
    public void InFlightMessageCannotAlsoStartANewTurn()
    {
        var box = new MessageOutbox();
        var profile = new BackendProfile(BackendKind.Codex);
        var message = new ChatSubmission("hello", profile, PermissionMode.Plan);
        var item = new PendingMessage(message, null) { Sending = true };
        box.Items.Add(item);
        Assert.IsNull(box.TakeNext());
        Assert.AreSame(item, box.Items.Single());
    }
}
