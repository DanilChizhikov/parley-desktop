using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Codex;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatPlanPresentationTests
{
    [TestMethod]
    public void RestoresCodexChecklistAndExplanationWithTheTranscript()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Plan the change");
        var steps = new[] { new CodexPlanStep("Read the project", "completed"), new CodexPlanStep("Write a summary", "inProgress") };
        var plan = new CodexPlanUpdated(steps, "Review the files first.");
        transcript.Publish(new BackendEventReceived(id, plan));

        var replay = new ChatTranscript();
        var records = transcript.Presentation(id);
        for (var index = 0; index < records.Count; index++)
        {
            var entry = new SessionHistoryEntry(index + 1, records[index]);
            replay.Restore(entry);
        }

        Assert.HasCount(2, replay.Todos);
        Assert.AreEqual("Read the project", replay.Todos[0].Text);
        Assert.AreEqual(ChatTodoStatus.Completed, replay.Todos[0].Status);
        Assert.AreEqual(ChatTodoStatus.InProgress, replay.Todos[1].Status);
        StringAssert.Contains(replay.LatestPlan, "Review the files first.");
    }

    [TestMethod]
    public void ReadsChecklistFromStreamedClaudeToolArguments()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Plan the change");
        var call = new ToolCall("todos", "TodoWrite", "{}");
        transcript.Publish(new BackendEventReceived(id, new ToolStarted(call)));
        transcript.Publish(new BackendEventReceived(id, new ToolInputDelta("todos", """{"todos":[""")));
        transcript.Publish(new BackendEventReceived(id, new ToolInputDelta("todos",
            """{"content":"Read the project","activeForm":"Reading project","status":"in_progress"}]}""")));
        transcript.Publish(new BackendEventReceived(id, new ToolCompleted("todos", "Updated.", false)));

        var todo = transcript.Todos.Single();
        Assert.AreEqual("Read the project", todo.Text);
        Assert.AreEqual("Reading project", todo.ActiveText);
        Assert.AreEqual(ChatTodoStatus.InProgress, todo.Status);
    }
}
