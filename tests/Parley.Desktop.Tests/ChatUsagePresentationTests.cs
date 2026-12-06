using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatUsagePresentationTests
{
    [TestMethod]
    public void RestoredTurnUsesRecordedModelAndDoesNotDoubleCountCachedInput()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript { ModelLabel = "original model" };
        transcript.BeginTurn(id, "Prompt");
        var usage = new UsageReported(100, 20)
        {
            CacheReadTokens = 40, CacheWriteTokens = 10, ReasoningTokens = 8, InputIncludesCachedTokens = true
        };
        transcript.Publish(new BackendEventReceived(id, usage));
        transcript.Publish(new BackendEventReceived(id, new ContextUsageReported(1_200, 4_000)));
        var presentation = transcript.Presentation(id).Single();

        var replay = new ChatTranscript { ModelLabel = "different model" };
        var basic = new SessionRecord("usage", id) { InputTokens = 100, OutputTokens = 20 };
        replay.Restore(new SessionHistoryEntry(1, basic));
        replay.Restore(new SessionHistoryEntry(2, presentation));

        var turn = replay.Usage.Turns.Single();
        Assert.AreEqual("original model", turn.Model);
        Assert.AreEqual(60L, turn.Input);
        Assert.AreEqual(20L, turn.Output);
        Assert.AreEqual(40L, turn.CacheRead);
        Assert.AreEqual(10L, turn.CacheWrite);
        Assert.AreEqual(8L, turn.Reasoning);
        Assert.AreEqual(1_200L, replay.Usage.PeakContext);
    }
}
