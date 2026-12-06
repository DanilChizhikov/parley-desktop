using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Xml.Linq;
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

    [TestMethod]
    public void ExportsToolOnlyTurnsFromTheJournalWithoutInventingTokenUsage()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        var started = new SessionRecord("tool_started", id) { CallId = "read", Tool = "read_file", ArgumentsJson = "{}" };
        var completed = new SessionRecord("tool_completed", id) { CallId = "read", Result = "File missing", IsError = true };
        transcript.Restore(new SessionHistoryEntry(1, started));
        transcript.Restore(new SessionHistoryEntry(2, completed));

        var report = XElement.Parse(transcript.Usage.Export());
        var turn = report.Elements("turn").Single();
        var tool = turn.Elements("tool").Single();
        Assert.AreEqual(id.ToString(), (string?)turn.Attribute("id"));
        Assert.IsNull(turn.Attribute("input"));
        Assert.AreEqual("read_file", (string?)tool.Attribute("name"));
        Assert.AreEqual(12, (int?)tool.Attribute("characters"));
        Assert.AreEqual(true, (bool?)tool.Attribute("failed"));
    }
}
