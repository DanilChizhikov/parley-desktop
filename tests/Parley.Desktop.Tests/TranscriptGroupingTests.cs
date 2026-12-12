using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class TranscriptGroupingTests
{
    [TestMethod]
    public void GroupsReadAndSearchWithoutCrossingTurnsOrHidingFailures()
    {
        var turn = Guid.NewGuid();
        var nextTurn = Guid.NewGuid();
        ChatLine[] lines =
        [
            Tool(turn, "read_file", ToolRunStatus.Done),
            Tool(turn, "search", ToolRunStatus.Done),
            Tool(turn, "search", ToolRunStatus.Failed),
            Tool(turn, "read_file", ToolRunStatus.Done),
            Tool(nextTurn, "read_file", ToolRunStatus.Done),
            Tool(nextTurn, "read_file", ToolRunStatus.Running),
        ];

        Assert.IsTrue(TranscriptGrouping.CanGroup(lines[0]));
        Assert.AreEqual(2, TranscriptGrouping.End(lines, 0, lines.Length));
        Assert.IsFalse(TranscriptGrouping.CanGroup(lines[2]));
        Assert.AreEqual(4, TranscriptGrouping.End(lines, 3, lines.Length));
        Assert.IsFalse(TranscriptGrouping.CanGroup(lines[5]));
    }

    [TestMethod]
    public void ToolTimingSurvivesHistoryReplay()
    {
        var turn = Guid.NewGuid();
        var transcript = new ChatTranscript();
        var started = new ToolStarted(new ToolCall("read", "read_file", """{"path":"README.md"}"""));
        var complete = new ToolCompleted("read", "sample", false);
        transcript.Publish(new BackendEventReceived(turn, started));
        transcript.Publish(new BackendEventReceived(turn, complete));
        var line = transcript.Lines.Single();
        Assert.IsNotNull(line.StartedAt);
        Assert.IsNotNull(line.FinishedAt);

        var restored = new ChatTranscript();
        var begin = new SessionRecord("tool_started", turn) { CallId = "read", Tool = "read_file" };
        var finish = new SessionRecord("tool_completed", turn) { CallId = "read", Result = "sample" };
        restored.Restore(new SessionHistoryEntry(1, begin));
        restored.Restore(new SessionHistoryEntry(2, finish));
        var timings = transcript.Presentation(turn).Single(record => record.Code == "desktop_tool_times");
        restored.Restore(new SessionHistoryEntry(3, timings));

        Assert.AreEqual(line.StartedAt, restored.Lines.Single().StartedAt);
        Assert.AreEqual(line.FinishedAt, restored.Lines.Single().FinishedAt);
    }

    private static ChatLine Tool(Guid turn, string name, ToolRunStatus status)
    {
        var call = new ChatToolCall(name, name) { Status = status };
        return new ChatLine("SpeakerTool") { TurnId = turn, Tool = call };
    }
}
