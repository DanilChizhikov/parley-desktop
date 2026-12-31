using Microsoft.VisualStudio.TestTools.UnitTesting;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Workspace;
using Parley.Core;
using System.Text.Json;
using Parley.Core.Mcp;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ProposalRoundTests
{
    private const string Round = """
        ```parley-proposals
        [{"title":"Storage","why":"Offline","a":"Files","b":"SQLite","c":"Memory"},
         {"title":"Export","why":"Sharing","a":"JSON","b":"CSV","c":"XML"}]
        ```
        """;

    [TestMethod]
    public void ShortAnswersAndUndoPreserveOpenChoicesAcrossRounds()
    {
        var first = ProposalRound.Parse(Round, null)!;
        Assert.IsFalse(first.TryReply("3C"));
        Assert.IsTrue(first.TryReply("2b"));
        Assert.AreEqual(1, first.Open);
        var feedback = first.Feedback("Check compatibility", false);
        StringAssert.Contains(feedback, "CSV");
        StringAssert.Contains(feedback, "Check compatibility");
        StringAssert.Contains(feedback, "open");
        var next = ProposalRound.Parse(Round, first)!;
        Assert.AreEqual('B', next.Items[1].Choice);
        next.Items[1].Choice = null;
        Assert.AreEqual(2, next.Open);
        var final = next.Feedback("", true);
        StringAssert.Contains(final, "Files");
        StringAssert.Contains(final, "JSON");
        StringAssert.Contains(final, "final plan");
        Assert.AreEqual(0, next.Open);
    }

    [TestMethod]
    public async Task ProposalActionsOnlyRequestASeparatePlanReview()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await DialogTests.RunAsync(VerifyCardAsync, timeout.Token);
    }

    private static Task<bool> VerifyCardAsync()
    {
        var round = ProposalRound.Parse(Round, null)!;
        string? submitted = null;
        var card = new ProposalReviewCard(round, (text, _) => { submitted = text; return true; });
        var input = card.Footer.Children.OfType<TextBox>().Single();
        input.Text = "2b";
        var send = card.Footer.Children.OfType<Button>().First();
        var click = new RoutedEventArgs(Button.ClickEvent);
        send.RaiseEvent(click);
        Assert.AreEqual('B', round.Items[1].Choice);
        Assert.IsNull(submitted);
        var finish = card.Footer.Children.OfType<Button>().Last();
        var accept = new RoutedEventArgs(Button.ClickEvent);
        finish.RaiseEvent(accept);
        StringAssert.Contains(submitted, "final plan");
        StringAssert.Contains(submitted, "CSV");
        Assert.IsFalse(card.Footer.IsEnabled);
        return Task.FromResult(true);
    }

    [TestMethod]
    public void ExplicitFeedbackChainDoesNotCarryChoicesIntoAnUnrelatedTurn()
    {
        var profile = new BackendProfile(BackendKind.OpenAi);
        var options = new ChatOptions { Planning = PlanningStyle.ProposalReview };
        var chain = new ProposalReviewChain();
        var firstKey = new ProposalReviewKey(Guid.NewGuid(), null, profile);
        var first = chain.Present(firstKey, Round)!;
        first.TryReply("2B");
        var token = chain.BeginFeedback(firstKey, first, (first.Feedback("revise", false), false));
        Assert.IsNotNull(token);
        chain.BeginSubmission(new ChatSubmission("unrelated", profile, PermissionMode.Plan) { Options = options });
        var independent = chain.Present(new ProposalReviewKey(Guid.NewGuid(), null, profile), Round)!;
        Assert.AreEqual(2, independent.Open);
        var nextKey = new ProposalReviewKey(Guid.NewGuid(), null, profile);
        var current = chain.Present(nextKey, Round)!;
        current.TryReply("2B");
        var message = current.Feedback("revise", false);
        token = chain.BeginFeedback(nextKey, current, (message, false));
        chain.BeginSubmission(new ChatSubmission(message, profile, PermissionMode.Plan) { Options = options, ProposalFeedbackToken = token });
        var revisionKey = new ProposalReviewKey(Guid.NewGuid(), null, profile);
        var revision = chain.Present(revisionKey, Round)!;
        Assert.AreEqual('B', revision.Items[1].Choice);
        Assert.AreEqual(1, revision.Open);
        var finalMessage = revision.Feedback("", true);
        token = chain.BeginFeedback(revisionKey, revision, (finalMessage, true));
        chain.BeginSubmission(new ChatSubmission(finalMessage, profile, PermissionMode.Plan) { Options = options, ProposalFeedbackToken = token });
        Assert.IsNull(chain.Present(new ProposalReviewKey(Guid.NewGuid(), null, profile), "# Final plan"));
        Assert.IsFalse(chain.BlocksFinalApproval);
        chain.Reset();
        Assert.AreEqual(2, chain.Present(new ProposalReviewKey(Guid.NewGuid(), null, profile), Round)!.Open);
    }

    [TestMethod]
    public void NativeSameTurnFeedbackRequiresExactPriorDecisionAndOpenQuestionsCannotDisappear()
    {
        var profile = new BackendProfile(BackendKind.Claude);
        var chain = new ProposalReviewChain();
        var turn = Guid.NewGuid();
        var firstKey = new ProposalReviewKey(turn, "one", profile);
        var first = chain.Present(firstKey, Round)!;
        first.TryReply("1B");
        Assert.IsNotNull(chain.BeginFeedback(firstKey, first, (first.Feedback("revise", false), false)));
        var secondKey = new ProposalReviewKey(turn, "two", profile);
        var second = chain.Present(secondKey, "# Premature final plan")!;
        Assert.AreSame(first, second);
        Assert.IsTrue(chain.BlocksFinalApproval);
        chain.Reset();
        var unrelated = chain.Present(new ProposalReviewKey(turn, "three", profile), Round)!;
        Assert.AreEqual(2, unrelated.Open);
    }

    [TestMethod]
    public void OverflowPreservesEveryPreviouslyUnansweredProposalAndBlocksFinalization()
    {
        var first = ProposalRound.Parse(MakeRound(0), null)!;
        var second = ProposalRound.Parse(MakeRound(12), first)!;
        Assert.AreEqual(24, second.Open);
        var overflow = ProposalRound.Parse(MakeRound(24), second)!;
        Assert.AreEqual(24, overflow.Open);
        Assert.AreEqual(12, overflow.Overflow);
        Assert.IsFalse(overflow.CanFinish);
        CollectionAssert.AreEquivalent(second.Items.Select(item => item.Title).ToArray(), overflow.Items.Select(item => item.Title).ToArray());
        Assert.ThrowsExactly<InvalidOperationException>(() => overflow.Feedback("", true));
        StringAssert.Contains(overflow.Feedback("", false), "Do not finalize");
        var following = ProposalRound.Parse(MakeRound(0), overflow)!;
        Assert.IsFalse(following.CanFinish);
        Assert.AreEqual(24, following.Open);
    }

    [TestMethod]
    [DataRow("# Early prose")]
    [DataRow("```parley-proposals\n[invalid]\n```")]
    public void PrematureOrMalformedFirstReviewCannotBecomeFinalApproval(string text)
    {
        var chain = new ProposalReviewChain();
        var profile = new BackendProfile(BackendKind.OpenAi);
        var key = new ProposalReviewKey(Guid.NewGuid(), null, profile);
        Assert.IsNull(chain.Present(key, text));
        Assert.IsTrue(chain.BlocksOutbox);
        Assert.IsTrue(chain.BlocksFinalApproval);
        Assert.IsFalse(chain.CanApprove(key));
        chain.Reset();
        Assert.IsNull(chain.Present(key, text));
        Assert.IsFalse(chain.CanApprove(key));
        chain.Discard();
        Assert.IsFalse(chain.BlocksOutbox);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task NativeProposalRejectionAndFailedOrMissingFollowUpCannotDrainQueuedEdits(bool malformed, bool failure)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
            var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
            var profile = new BackendProfile(BackendKind.Codex);
            var saved = await persistence.CreateAsync(profile, token);
            var options = new ChatOptions { Planning = PlanningStyle.ProposalReview };
            saved = saved with { Mode = PermissionMode.Plan, Options = options };
            var configuration = await configurations.LoadAsync(folder.Path, token);
            var backend = new NativeProposalBackend(malformed, failure);
            await using var chat = new ProjectChat((folder.Path, saved, persistence), await persistence.AcquireAsync(saved, token),
                (_ => backend, configurations, configuration));
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan) { Options = options }, token));
            while (chat.Approval is null && chat.IsRunning)
                await Task.Delay(10, token);
            var pending = chat.Approval;
            Assert.IsNotNull(pending);
            Assert.IsTrue(chat.Start(new ChatSubmission("Queued edit", profile, PermissionMode.AcceptEdits), token));
            pending.Respond(new ApprovalDecision(true), PermissionMode.AcceptEdits);
            Assert.IsNull(pending.Decision);
            var key = new ProposalReviewKey(pending.TurnId, pending.Call.Id, profile);
            var round = chat.ProposalReview.Present(key, malformed ? "# Premature prose" : Round);
            const string feedback = "Revise and present proposals again";
            var feedbackToken = round is null ? chat.ProposalReview.BeginRecoveryFeedback(key, feedback)
                : chat.ProposalReview.BeginFeedback(key, round, (feedback, false));
            Assert.IsNotNull(feedbackToken);
            pending.Respond(new ApprovalDecision(false, Message: feedback));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.HasCount(2, backend.Turns);
            Assert.AreEqual(PermissionMode.Plan, backend.Turns[1].Mode);
            Assert.AreEqual(1, chat.QueuedCount);
            Assert.IsTrue(chat.HasPendingResponseReview);
            Assert.IsFalse(chat.CanApproveResponseReview);
            var deferred = chat.Outbox.Items.Single(item => item.Submission.Prompt == "Queued edit");
            await chat.SendPendingAsync(deferred, () => Task.FromResult(true));
            Assert.HasCount(2, backend.Turns);
            Assert.IsTrue(chat.DiscardResponseReview(chat.ResponseReviewTurn!.Value));
            Assert.IsFalse(chat.HasPendingResponseReview);
            Assert.AreEqual(1, chat.QueuedCount);
            return true;
        }, token);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task DiscardingPendingNativeProposalDoesNotReviseOrDrainUntilExplicitSend(bool malformed, bool lateClaude)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            using var http = new HttpClient();
            var processes = new DesktopProcessRunner();
            var configurations = new ProjectConfigurations(folder.Path, OsSecretStore.Create(processes), new McpTransportFactory(processes, http));
            var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
            var profile = new BackendProfile(lateClaude ? BackendKind.Claude : BackendKind.Codex);
            var options = new ChatOptions { Planning = PlanningStyle.ProposalReview };
            var saved = (await persistence.CreateAsync(profile, token)) with { Mode = PermissionMode.Plan, Options = options };
            var configuration = await configurations.LoadAsync(folder.Path, token);
            var backend = new NativeProposalBackend(malformed, failure: false, late: lateClaude);
            var owner = await persistence.AcquireAsync(saved, token);
            await using var chat = new ProjectChat((folder.Path, saved, persistence), owner,
                (_ => backend, configurations, configuration));
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan) { Options = options }, token));
            while (chat.Approval is null && chat.IsRunning)
                await Task.Delay(10, token);
            var pending = chat.Approval;
            Assert.IsNotNull(pending);
            Assert.IsTrue(chat.Start(new ChatSubmission("Queued edit", profile, PermissionMode.AcceptEdits), token));
            var key = new ProposalReviewKey(pending.TurnId, pending.Call.Id, profile);
            var round = chat.ProposalReview.Present(key, malformed ? "# Premature prose" : Round);
            Action discard = () => Assert.IsTrue(chat.DiscardNativeProposalReview(pending));
            Button button;
            if (round is null)
            {
                var card = new PlanReviewCard((_, _) => Assert.Fail("Unexpected plan response"),
                    new RequestCardContext(folder.Path, false), discard, false);
                button = card.Children.OfType<Button>().Last();
            }
            else
            {
                var card = new ProposalReviewCard(round, (_, _) => false, discard);
                button = card.Footer.Children.OfType<Button>().Single(item => Equals(item.Content, "Discard plan review"));
            }
            // The background callback passes the host's initial check now, but
            // is only dispatched on the UI queue after the synchronous discard.
            var staleActivitySeen = false;
            chat.Changed += current => staleActivitySeen |= current.HasBackgroundWork;
            backend.QueueStaleActivity();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (lateClaude)
            {
                try
                {
                    await backend.DenialReceived.Task.WaitAsync(token);
                    Assert.IsTrue(chat.IsRunning);
                    var fresh = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
                    var blocked = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.AcquireAsync(chat.Session, token));
                    Assert.AreEqual("desktop_retired_runtime_cleanup_failed", blocked.Code);
                    Assert.AreEqual(owner.Metadata.Id, chat.Session.ActiveRuntime);
                    var takeover = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.TakeoverAsync(owner.ActiveLease!, token));
                    Assert.AreEqual("desktop_retired_runtime_cleanup_failed", takeover.Code);
                    Assert.IsTrue(File.Exists(Path.Combine(folder.Path, ".parley", "sessions",
                        chat.Session.ActiveRuntime.ToString("D"), "desktop-retired-runtime.quarantine")));
                }
                finally
                {
                    backend.ReleaseHeldTurn.TrySetResult();
                }
            }
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.IsNotNull(backend.NativeDecision);
            Assert.IsFalse(backend.NativeDecision.Allowed);
            Assert.IsTrue(string.IsNullOrEmpty(backend.NativeDecision.Message));
            Assert.HasCount(1, backend.Turns);
            Assert.IsNull(chat.Approval);
            Assert.IsFalse(staleActivitySeen);
            Assert.IsFalse(chat.HasBackgroundWork);
            if (lateClaude)
            {
                Assert.IsNotNull(backend.LatePlanDecision);
                Assert.IsFalse(backend.LatePlanDecision.Allowed);
                Assert.IsNotNull(backend.LateOrdinaryDecision);
                Assert.IsFalse(backend.LateOrdinaryDecision.Allowed);
                Assert.IsTrue(backend.Cancelled);
                Assert.IsTrue(backend.Disposed);
            }
            Assert.IsFalse(chat.HasPendingResponseReview);
            Assert.AreEqual(1, chat.QueuedCount);
            var deferred = chat.Outbox.Items.Single(item => item.Submission.Prompt == "Queued edit");
            await chat.SendPendingAsync(deferred, () => Task.FromResult(true));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.HasCount(2, backend.Turns);
            Assert.AreEqual(PermissionMode.AcceptEdits, backend.Turns[1].Mode);
            Assert.AreEqual(0, chat.QueuedCount);
            return true;
        }, token);
    }

    private sealed class NativeProposalBackend(bool malformed, bool failure, bool late = false) : IAgentBackend, IBackgroundActivitySource
    {
        internal List<TurnRequest> Turns { get; } = [];
        internal ApprovalDecision? NativeDecision { get; private set; }
        internal ApprovalDecision? LatePlanDecision { get; private set; }
        internal ApprovalDecision? LateOrdinaryDecision { get; private set; }
        internal bool Cancelled { get; private set; }
        internal bool Disposed { get; private set; }
        internal TaskCompletionSource DenialReceived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseHeldTurn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IBackgroundActivityHost? _activity;
        public bool HasPendingTurn => false;
        public IReadOnlyList<BackgroundTask> BackgroundTasks => [];
        public void AttachActivityHost(IBackgroundActivityHost? host) => _activity = host;
        internal void QueueStaleActivity() =>
            _activity?.OnBackgroundTasksChanged([new BackgroundTask("stale", "local_agent", "Late activity")]);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            Turns.Add(request);
            if (Turns.Count == 1)
            {
                await sink.PublishAsync(new BackendSessionStarted("same-session"), cancellationToken);
                var text = malformed ? "# Premature prose" : Round;
                var arguments = JsonSerializer.Serialize(new { plan = text });
                var approval = new ToolCall("proposal", "ExitPlanMode", arguments) { IsPlanReview = true };
                NativeDecision = await sink.RequestApprovalAsync(approval, cancellationToken);
                if (late)
                {
                    try
                    {
                        LatePlanDecision = await sink.RequestApprovalAsync(new ToolCall("late-plan", "ExitPlanMode", arguments) { IsPlanReview = true }, cancellationToken);
                        LateOrdinaryDecision = await sink.RequestApprovalAsync(new ToolCall("late-tool", "Bash", "{}"), cancellationToken);
                        DenialReceived.TrySetResult();
                        // Deliberately hold this fake provider beyond the denial
                        // so the test sees durable intent before RunTurn returns.
                        await ReleaseHeldTurn.Task;
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        Cancelled = true;
                        throw;
                    }
                }
                return;
            }
            if (failure)
                throw new AgentBackendException("synthetic_failure", "Synthetic proposal failure");
            await sink.PublishAsync(new TextDelta("No new review"), cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private static string MakeRound(int from)
    {
        var items = Enumerable.Range(from, 12).Select(i => new { title = $"Decision {i}", why = "Reason", a = "A", b = "B", c = "C" });
        return "```parley-proposals\n" + JsonSerializer.Serialize(items) + "\n```";
    }

    [TestMethod]
    public void ChangedAlternativesRequireANewDecision()
    {
        var previous = ProposalRound.Parse(Round, null)!;
        previous.TryReply("1A");
        var changed = Round.Replace("Files", "Cloud");
        var next = ProposalRound.Parse(changed, previous)!;
        Assert.AreEqual(2, next.Open);
        Assert.IsNull(ProposalRound.Parse("# Final plan", previous));
        Assert.IsNull(ProposalRound.Parse("```parley-proposals\n[null]\n```", null));
        Assert.IsNull(ProposalRound.Parse("```parley-proposals\n[invalid]\n```", null));
    }
}
