using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class BackgroundWorkTests
{
    [TestMethod]
    public void RestoresAContinuationAsANoticeWithoutAUserMessage()
    {
        var user = Guid.NewGuid();
        var continuation = Guid.NewGuid();
        var transcript = new ChatTranscript();
        SessionRecord[] history =
        [
            new("turn_started", user) { Prompt = "Launch the agents", Mode = nameof(PermissionMode.Auto) },
            new("text", user) { Text = "Started." },
            new("turn_finished", user) { Status = nameof(TurnStatus.Completed) },
            new("turn_started", continuation) { Prompt = string.Empty, Mode = nameof(PermissionMode.Auto) },
            new("notice", continuation) { Code = TurnStarted.ContinuationNotice, Text = "Claude continued after background work." },
            new("text", continuation) { Text = "Both agents finished." },
            new("turn_finished", continuation) { Status = nameof(TurnStatus.Completed) }
        ];

        for (var index = 0; index < history.Length; index++)
        {
            transcript.Restore(new SessionHistoryEntry(index + 1, history[index]));
        }

        var lines = transcript.Lines.Where(line => line.TurnId == continuation).ToArray();
        Assert.IsFalse(lines.Any(line => line.Label == "SpeakerUser"));
        Assert.AreEqual(1, lines.Count(line => line.Label == "SpeakerNotice" && line.Code == TurnStarted.ContinuationNotice));
        Assert.AreEqual(1, transcript.Lines.Count(line => line.Label == "SpeakerUser"));
        Assert.IsFalse(transcript.HasIncompleteTurn);
    }

    [TestMethod]
    public void AnEmptyPromptWithoutTheMarkerStaysAUserMessage()
    {
        var turn = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.Restore(new SessionHistoryEntry(1, new SessionRecord("turn_started", turn) { Prompt = string.Empty, Mode = "Manual" }));
        transcript.Restore(new SessionHistoryEntry(2, new SessionRecord("text", turn) { Text = "Reply" }));

        Assert.AreEqual("SpeakerUser", transcript.Lines[0].Label);
        Assert.AreEqual(turn, transcript.Lines[0].TurnId);
    }

    [TestMethod]
    public void ABackgroundAgentCardRunsUntilItsTaskEnds()
    {
        var turn = Guid.NewGuid();
        var transcript = new ChatTranscript();
        transcript.BeginTurn(turn, "Review the docs in the background");
        var task = new BackgroundTask("task-1", "local_agent", "Review docs") { ToolUseId = "agent-1" };

        // The CLI reports the task before the tool's immediate "launched" result.
        transcript.TrackBackgroundTask(task, finished: false);
        Publish(transcript, turn, new ToolStarted(new ToolCall("agent-1", "Agent", """{"run_in_background":true}""")));
        Publish(transcript, turn, new ToolCompleted("agent-1", "Async agent launched successfully.", false));
        transcript.Publish(new TurnFinished(turn, TurnStatus.Completed));

        var card = transcript.Lines.Single(line => line.Tool?.Id == "agent-1");
        Assert.AreEqual(ToolRunStatus.Running, card.Tool!.Status);
        Assert.IsTrue(card.IsLive);

        transcript.TrackBackgroundTask(task with { Status = "completed", Summary = "Docs are fine." }, finished: true);

        Assert.AreEqual(ToolRunStatus.Done, card.Tool.Status);
        Assert.AreEqual("Docs are fine.", card.Tool.Result);
        Assert.IsFalse(card.IsLive);
    }

    [TestMethod]
    public async Task EvictionKeepsChatsWithBackgroundWork()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var configurations = new ProjectConfigurations(temp.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
        var locks = new OperatingSystemSessionFileLocks();
        var cache = new ProjectChatCache();
        var chats = new List<ProjectChat>();
        try
        {
            for (var index = 0; index < 6; index++)
            {
                var root = Directory.CreateDirectory(Path.Combine(temp.Path, index.ToString())).FullName;
                var persistence = new ChatPersistence(root, locks);
                var saved = await persistence.CreateAsync(new BackendProfile(BackendKind.Claude), deadline.Token);
                var configuration = await configurations.LoadAsync(root, deadline.Token);
                var access = await persistence.AcquireAsync(saved, deadline.Token);
                Func<BackendProfile, IAgentBackend> backend = _ => throw new InvalidOperationException();
                var chat = new ProjectChat((root, saved, persistence), access, (backend, configurations, configuration));
                chats.Add(chat);
                cache.Add(chat);
            }

            // Recency is chats[5] (newest) .. chats[0] (oldest); the oldest two fall past the inactive limit.
            chats[0].ApplyBackgroundTasks([new BackgroundTask("task-1", "local_agent", "Review docs")]);
            var evicted = cache.TakeEvictions((Guid?)null);

            Assert.AreEqual(ProjectStatus.Running, chats[0].Status);
            CollectionAssert.DoesNotContain(evicted.ToList(), chats[0]);
            Assert.AreSame(chats[0], cache.Find(chats[0].Session.Id));
            CollectionAssert.Contains(evicted.ToList(), chats[1]);
        }
        finally
        {
            for (var index = 0; index < chats.Count; index++)
            {
                await chats[index].DisposeAsync();
            }
        }
    }

    private static void Publish(ChatTranscript transcript, Guid turn, BackendEvent value) =>
        transcript.Publish(new BackendEventReceived(turn, value));
}
