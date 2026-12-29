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

    [TestMethod]
    public void ClaudeControlOnlyPlanIsVisibleBeforeApprovalAndRestoresExactly()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Plan");
        var call = new ToolCall("review", "ExitPlanMode", """{"plan":"# Actual plan\nRead project."}""") { IsPlanReview = true };
        transcript.Publish(new BackendEventReceived(id, new ToolStarted(call with { ArgumentsJson = "{}" })));
        Assert.IsNull(transcript.LatestPlan);
        transcript.Publish(new ApprovalRequested(id, call));
        Assert.AreEqual("# Actual plan\nRead project.", transcript.LatestPlan);
        Assert.IsFalse(transcript.LatestPlanIsModeResponse);
        Assert.IsEmpty(transcript.Todos);
        var restored = new ChatTranscript();
        Restore(restored,
        [
            Start(id),
            new SessionRecord("tool_started", id) { CallId = call.Id, Tool = call.Name, ArgumentsJson = "{}" },
            new SessionRecord("approval_requested", id) { CallId = call.Id, Tool = call.Name, ArgumentsJson = call.ArgumentsJson },
        ]);
        Assert.AreEqual(transcript.LatestPlan, restored.LatestPlan);
        Assert.IsEmpty(restored.Todos);
    }

    [TestMethod]
    public void ClaudeCompleteTaskArgumentsReplacePartialAndConfirmedResultsPreserveTaskIds()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        var records = new List<SessionRecord> { Start(id) };
        transcript.BeginTurn(id, "Plan");
        void Complete(string callId, string name, string arguments, string? result, bool error = false)
        {
            var start = new ToolCall(callId, name, "{}");
            transcript.Publish(new BackendEventReceived(id, new ToolStarted(start)));
            transcript.Publish(new BackendEventReceived(id, new ToolInputDelta(callId, """{"partial":""")));
            transcript.Publish(new BackendEventReceived(id, new ToolInputSnapshot(callId, arguments)));
            transcript.Publish(new BackendEventReceived(id, new ToolCompleted(callId, "model-facing text", error) { StructuredResultJson = result }));
            records.Add(new SessionRecord("tool_started", id) { CallId = callId, Tool = name, ArgumentsJson = "{}" });
            records.Add(new SessionRecord("tool_input", id) { CallId = callId, ArgumentsJson = """{"partial":""" });
            records.Add(new SessionRecord("tool_input", id) { CallId = callId, ArgumentsJson = "", UpdatedArgumentsJson = arguments });
            records.Add(new SessionRecord("tool_completed", id) { CallId = callId, Result = "model-facing text", IsError = error, Text = result });
        }

        Complete("create1", "TaskCreate", """{"subject":"Read","activeForm":"Reading"}""", """{"task":{"id":"1","subject":"Read"}}""");
        Complete("create2", "TaskCreate", """{"subject":"Test"}""", """{"task":{"id":"2","subject":"Test"}}""");
        Assert.HasCount(2, transcript.Todos);
        Assert.AreEqual("1", transcript.Todos[0].ClaudeTaskId);
        Assert.AreEqual("Reading", transcript.Todos[0].ActiveText);
        Assert.AreEqual(ChatTodoStatus.Pending, transcript.Todos[0].Status);

        Complete("start1", "TaskUpdate", """{"taskId":"1","status":"in_progress"}""",
            """{"success":true,"taskId":"1","updatedFields":["status"],"statusChange":{"from":"pending","to":"in_progress"}}""");
        Complete("failed", "TaskUpdate", """{"taskId":"1","status":"completed"}""",
            """{"success":true,"taskId":"1","updatedFields":["status"]}""", true);
        Complete("mismatch", "TaskUpdate", """{"taskId":"1","status":"completed"}""",
            """{"success":true,"taskId":"2","updatedFields":["status"]}""");
        Complete("noid", "TaskCreate", """{"subject":"Ghost"}""", null);
        Assert.HasCount(2, transcript.Todos);
        Assert.AreEqual(ChatTodoStatus.InProgress, transcript.Todos[0].Status);
        Assert.AreEqual(ChatTodoStatus.Pending, transcript.Todos[1].Status);

        Complete("get", "TaskGet", """{"taskId":"1"}""",
            """{"task":{"id":"1","subject":"Read revised","status":"completed"}}""");
        Complete("list", "TaskList", "{}", """{"tasks":[{"id":"1","subject":"Read revised","status":"completed"},{"id":"2","subject":"Test","status":"pending"}]}""");
        Complete("duplicate-list", "TaskList", "{}", """{"tasks":[{"id":"1","subject":"Ghost","status":"pending"},{"id":"1","subject":"Other","status":"pending"}]}""");
        Complete("unconfirmed-delete", "TaskUpdate", """{"taskId":"2","status":"deleted"}""",
            """{"success":true,"taskId":"2","updatedFields":[]}""");
        Complete("mismatched-delete", "TaskUpdate", """{"taskId":"2","status":"deleted"}""",
            """{"success":true,"taskId":"2","updatedFields":["status"],"statusChange":{"to":"completed"}}""");
        Assert.HasCount(2, transcript.Todos);
        Complete("delete", "TaskUpdate", """{"taskId":"2","status":"deleted"}""",
            """{"success":true,"taskId":"2","updatedFields":["status"]}""");
        Assert.HasCount(1, transcript.Todos);
        Assert.AreEqual("Read revised", transcript.Todos[0].Text);
        Assert.AreEqual(ChatTodoStatus.Completed, transcript.Todos[0].Status);

        var replay = new ChatTranscript();
        Restore(replay, records);
        CollectionAssert.AreEqual(transcript.Todos.ToArray(), replay.Todos.ToArray());
        Assert.AreEqual(transcript.LatestPlan, replay.LatestPlan);

        // Presentation snapshots remain compatible and preserve stable task identity for the next turn.
        var snapshot = new ChatTranscript();
        Restore(snapshot, transcript.Presentation(id));
        Assert.AreEqual("1", snapshot.Todos.Single().ClaudeTaskId);
        var next = Guid.NewGuid();
        snapshot.BeginTurn(next, "Continue");
        snapshot.Publish(new BackendEventReceived(next, new ToolStarted(new ToolCall("next", "TaskUpdate", """{"taskId":"1","status":"pending"}"""))));
        snapshot.Publish(new BackendEventReceived(next, new ToolCompleted("next", "", false)
        {
            StructuredResultJson = """{"success":true,"taskId":"1","updatedFields":["status"]}""",
        }));
        Assert.AreEqual(ChatTodoStatus.Pending, snapshot.Todos.Single().Status);
    }

    [TestMethod]
    public void CodexRevisedNativePlanOverridesOldPlanAndChecklistDoesNotEraseIt()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Plan");
        transcript.Publish(new BackendEventReceived(id, new CodexPlanUpdated([new CodexPlanStep("Old step", "pending")])));
        transcript.Publish(new BackendEventReceived(id, new ToolStarted(new ToolCall("plan1", "Plan", "{}"))));
        transcript.Publish(new BackendEventReceived(id, new ToolCompleted("plan1", "# First native plan")));
        transcript.Publish(new BackendEventReceived(id, new ToolStarted(new ToolCall("plan2", "Plan", "{}"))));
        transcript.Publish(new BackendEventReceived(id, new ToolCompleted("plan2", "# Revised native plan")));
        transcript.Publish(new BackendEventReceived(id, new CodexPlanUpdated([new CodexPlanStep("New step", "inProgress")])));
        Assert.AreEqual("# Revised native plan", transcript.LatestPlan);
        Assert.AreEqual("New step", transcript.Todos.Single().Text);
        var restored = new ChatTranscript();
        Restore(restored, transcript.Presentation(id));
        Assert.AreEqual(transcript.LatestPlan, restored.LatestPlan);
        CollectionAssert.AreEqual(transcript.Todos.ToArray(), restored.Todos.ToArray());
    }

    [TestMethod]
    [DataRow(TurnStatus.Completed)]
    [DataRow(TurnStatus.Cancelled)]
    [DataRow(TurnStatus.Failed)]
    public void OpenAiPlanModeResponseIsOnlyPromotedAfterSuccessfulTurnAndNeverInventsTodos(TurnStatus status)
    {
        var id = Guid.NewGuid();
        const string text = "# Actual API plan\n1. Read.\n2. Verify.";
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Plan");
        transcript.Publish(new BackendEventReceived(id, new TextDelta(text)));
        Assert.IsNull(transcript.LatestPlan);
        transcript.Publish(new BackendEventReceived(id, new PlanModeResponseReported(text)));
        Assert.IsNull(transcript.LatestPlan);
        transcript.Publish(new TurnFinished(id, status));
        Assert.AreEqual(status == TurnStatus.Completed ? text : null, transcript.LatestPlan);
        Assert.AreEqual(status == TurnStatus.Completed, transcript.LatestPlanIsModeResponse);
        Assert.IsEmpty(transcript.Todos);
        var replay = new ChatTranscript();
        Restore(replay,
        [
            Start(id),
            new SessionRecord("text", id) { Text = text },
            new SessionRecord("openai_round", id) { Result = "[]", Code = "plan_mode_response", Text = text },
            new SessionRecord("turn_finished", id) { Status = status.ToString() },
        ]);
        Assert.AreEqual(transcript.LatestPlan, replay.LatestPlan);
        Assert.AreEqual(transcript.LatestPlanIsModeResponse, replay.LatestPlanIsModeResponse);
        Assert.IsEmpty(replay.Todos);
    }

    [TestMethod]
    public void OrdinaryApiProseIsNotAPlanButExplicitToolChecklistStillWorks()
    {
        var id = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(id, "Normal");
        transcript.Publish(new BackendEventReceived(id, new TextDelta("# Headline\n- [ ] Ordinary text")));
        transcript.Publish(new TurnFinished(id, TurnStatus.Completed));
        Assert.IsNull(transcript.LatestPlan);
        Assert.IsEmpty(transcript.Todos);

        var next = Guid.NewGuid();
        transcript.BeginTurn(next, "Explicit tool response");
        var arguments = """{"plan":[{"step":"Review files","status":"completed"}],"explanation":"Use read-only checks."}""";
        transcript.Publish(new BackendEventReceived(next, new ToolStarted(new ToolCall("update", "update_plan", "{}"))));
        transcript.Publish(new BackendEventReceived(next, new ToolInputDelta("update", arguments)));
        transcript.Publish(new BackendEventReceived(next, new ToolCompleted("update", "Updated")));
        Assert.AreEqual("Review files", transcript.Todos.Single().Text);
        StringAssert.Contains(transcript.LatestPlan, "Use read-only checks.");
        Assert.IsFalse(transcript.LatestPlanIsModeResponse);
    }

    private static SessionRecord Start(Guid id) => new("turn_started", id) { Prompt = "Plan", Mode = nameof(PermissionMode.Plan) };

    private static void Restore(ChatTranscript transcript, IReadOnlyList<SessionRecord> records)
    {
        for (var index = 0; index < records.Count; index++)
            transcript.Restore(new SessionHistoryEntry(index + 1, records[index]));
    }
}
