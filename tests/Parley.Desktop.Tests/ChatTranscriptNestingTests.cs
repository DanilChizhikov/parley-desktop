using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatTranscriptNestingTests
{
    [TestMethod]
    public void NestsSubagentToolsUnderTheirTaskAndRestoresTheLinks()
    {
        var turn = Guid.NewGuid();
        var parents = new Dictionary<string, string> { ["read-1"] = "task-1" };
        var transcript = new ChatTranscript { ResolveParent = id => parents.GetValueOrDefault(id) };
        transcript.BeginTurn(turn, "Explore");
        Publish(transcript, turn, new ToolStarted(new ToolCall("task-1", "Task", """{"description":"Map files"}""")));
        Publish(transcript, turn, new ToolStarted(new ToolCall("read-1", "Read", """{"file_path":"a.cs"}""")));
        Publish(transcript, turn, new ToolCompleted("read-1", "contents", false));
        Publish(transcript, turn, new ToolCompleted("task-1", "done", false));

        var task = transcript.Lines.Single(line => line.Tool?.Id == "task-1");
        Assert.IsFalse(transcript.Lines.Any(line => line.Tool?.Id == "read-1"));
        Assert.AreEqual("read-1", task.Tool!.Children.Single().Tool!.Id);
        Assert.AreEqual(ToolRunStatus.Done, task.Tool.Children[0].Tool!.Status);

        var records = transcript.Presentation(turn);
        var links = records.Single(record => record.Code == "desktop_tool_parents");
        var restored = new ChatTranscript();
        restored.BeginTurn(turn, "Explore");
        Publish(restored, turn, new ToolStarted(new ToolCall("task-1", "Task", "{}")));
        Publish(restored, turn, new ToolStarted(new ToolCall("read-1", "Read", "{}")));
        Assert.AreEqual(3, restored.Lines.Count);
        restored.Restore(new SessionHistoryEntry(1, links));

        Assert.AreEqual(2, restored.Lines.Count);
        Assert.AreEqual("read-1", restored.Lines.Single(line => line.Tool?.Id == "task-1").Tool!.Children.Single().Tool!.Id);
    }

    [TestMethod]
    public void MarksUnfinishedToolsStoppedWhenTheTurnEnds()
    {
        var turn = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(turn, "Run");
        Publish(transcript, turn, new ToolStarted(new ToolCall("bash-1", "Bash", """{"command":"sleep 10"}""")));
        transcript.Publish(new TurnFinished(turn, TurnStatus.Cancelled, null));

        Assert.AreEqual(ToolRunStatus.Stopped, transcript.Lines.Single(line => line.Tool is not null).Tool!.Status);
    }

    private static void Publish(ChatTranscript transcript, Guid turn, BackendEvent value) =>
        transcript.Publish(new BackendEventReceived(turn, value));
}
