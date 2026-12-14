using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ContextHandoffTests
{
    [TestMethod]
    public void SnapshotEndsAtSelectedMessageAndUsesCompletedDialogueOnly()
    {
        var transcript = new ChatTranscript();
        var completed = Guid.NewGuid();
        transcript.BeginTurn(completed, "Read the README");
        transcript.Publish(new BackendEventReceived(completed, new ReasoningDelta("Private reasoning")));
        transcript.Publish(new BackendEventReceived(completed, new TextDelta("The README is available.")));
        transcript.Publish(new TurnFinished(completed, TurnStatus.Completed));
        var userMessage = transcript.Lines[0];

        var failed = Guid.NewGuid();
        transcript.BeginTurn(failed, "An interrupted request");
        transcript.Publish(new BackendEventReceived(failed, new TextDelta("Partial result")));
        transcript.Publish(new TurnFinished(failed, TurnStatus.Failed));

        CollectionAssert.AreEqual(new[] { "User: Read the README" }, transcript.HandoffMessages(userMessage, false));
        CollectionAssert.AreEqual(new[] { "Assistant: The README is available." }, transcript.HandoffMessages(null, true));
    }
}
