using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class LeadAgentTests
{
    private static readonly BackendProfile Profile = new(BackendKind.Claude) { Model = "worker-model", Effort = "high" };

    [TestMethod]
    public async Task RetryingRequestUsesCurrentProfileAndModeAndRejectedPlanIsNotDirect()
    {
        var selected = new BackendProfile(BackendKind.Codex);
        var attempts = new List<LeadRequestEntry>();
        var services = (
            (Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>>)((turn, _) =>
            {
                attempts.Add(turn.Request);
                return Task.FromResult(new LeadSupervisorReport(TurnStatus.Completed, null, "No plan")
                { Error = "No valid lead plan was accepted." });
            }),
            (Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>>)((_, _, _) => throw new InvalidOperationException()),
            (Func<LeadSnapshot, Task>)(_ => Task.CompletedTask),
            (Func<CancellationToken, Task<IDisposable>>)(_ => Task.FromResult<IDisposable>(new EmptyLease())));
        var run = new LeadCoordinator(new LeadSnapshot(new LeadSettings(Profile, Profile)), services, CancellationToken.None);
        run.Submit("request", PermissionMode.BypassPermissions, Profile);
        await run.WaitAsync();
        var entry = run.Snapshot.Requests.Single();
        Assert.IsFalse(entry.Direct);
        Assert.IsNotNull(entry.Error);
        run.Retry(entry.Id, string.Empty, PermissionMode.Manual, selected);
        await run.WaitAsync();
        Assert.HasCount(2, attempts);
        Assert.AreEqual(PermissionMode.Manual, attempts[1].Mode);
        Assert.AreEqual(selected, attempts[1].Supervisor);
    }

    [TestMethod]
    public void PlanValidatesGraphAndRejectsCyclesOrTraversal()
    {
        var request = Guid.NewGuid();
        var nodes = LeadPlan.Parse("""
            [{"key":"a","title":"Read A","brief":"Read A","role":"Reader","readOnly":true,"files":["a.txt"],"dependsOn":[]},
             {"key":"b","title":"Edit B","brief":"Edit B","role":"Writer","readOnly":false,"files":["b.txt"],"dependsOn":["a"]}]
            """, (request, []));
        Assert.AreEqual(nodes[0].Id, nodes[1].Dependencies.Single());
        Assert.IsTrue(nodes.All(row => row.RequestId == request));
        Assert.ThrowsExactly<InvalidDataException>(() => LeadPlan.Parse("""
            [{"key":"a","title":"A","brief":"A","role":"Writer","readOnly":false,"files":["../outside"],"dependsOn":[]}]
            """, (request, [])));
        Assert.ThrowsExactly<InvalidDataException>(() => LeadPlan.Parse("""
            [{"key":"a","title":"A","brief":"A","role":"Writer","readOnly":false,"files":[],"dependsOn":["b"]},
             {"key":"b","title":"B","brief":"B","role":"Writer","readOnly":false,"files":[],"dependsOn":["a"]}]
            """, (request, [])));
    }

    [TestMethod]
    public void ScopeConflictIncludesDirectoryAndUnknownScopes()
    {
        var write = new LeadTaskEntry(Guid.NewGuid(), "A", "A") { Files = ["src"] };
        var nested = new LeadTaskEntry(Guid.NewGuid(), "B", "B") { Files = ["src/A.cs"] };
        var separate = new LeadTaskEntry(Guid.NewGuid(), "C", "C") { Files = ["tests"] };
        Assert.IsTrue(LeadPlan.Conflicts(write, nested));
        Assert.IsFalse(LeadPlan.Conflicts(write, separate));
        Assert.IsTrue(LeadPlan.Conflicts(write, separate with { Files = ["*"] }));
        Assert.IsFalse(LeadPlan.Conflicts(write with { ReadOnly = true }, nested with { ReadOnly = true }));
    }

    [TestMethod]
    public async Task DisjointTasksEnterConcurrentlyButOverlappingScopeWaitsForReview()
    {
        var firstRelease = new TaskCompletionSource();
        var reviewRelease = new TaskCompletionSource();
        var firstEntered = new TaskCompletionSource();
        var secondEntered = new TaskCompletionSource();
        var reviewEntered = new TaskCompletionSource();
        var conflictEntered = new TaskCompletionSource();
        var run = Run((_, _) => Task.FromResult("""
            [{"key":"a","title":"A","brief":"A","role":"Writer","readOnly":false,"files":["src"],"dependsOn":[]},
             {"key":"b","title":"B","brief":"B","role":"Writer","readOnly":false,"files":["tests"],"dependsOn":[]},
             {"key":"c","title":"C","brief":"C","role":"Writer","readOnly":false,"files":["src/a.cs"],"dependsOn":[]}]
            """), async (call, started, _) =>
            {
                var agent = Guid.NewGuid();
                started(agent);
                if (call.Task.Title == "A")
                {
                    (call.Reviewer ? reviewEntered : firstEntered).TrySetResult();
                    await (call.Reviewer ? reviewRelease : firstRelease).Task;
                }
                else if (!call.Reviewer)
                {
                    (call.Task.Title == "B" ? secondEntered : conflictEntered).TrySetResult();
                }
                var text = call.Reviewer ? """{"decision":"accepted","feedback":"Verified"}""" : "Result: done";
                return new LeadWorkerReport(agent, TurnStatus.Completed, text, 25);
            });
        run.Submit("parallel work");
        await Task.WhenAll(firstEntered.Task, secondEntered.Task).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsFalse(conflictEntered.Task.IsCompleted);
        firstRelease.TrySetResult();
        await reviewEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsFalse(conflictEntered.Task.IsCompleted);
        reviewRelease.TrySetResult();
        await run.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(conflictEntered.Task.IsCompleted);
        Assert.IsTrue(run.Snapshot.Tasks.All(row => row.Status == LeadTaskStatus.Accepted));
    }

    [TestMethod]
    public async Task PlanningIsFifoAndLaterPlanSeesEarlierTaskForDependencies()
    {
        var first = new TaskCompletionSource<string>();
        var firstEntered = new TaskCompletionSource();
        var secondEntered = new TaskCompletionSource();
        LeadCoordinator? run = null;
        run = Run((prompt, _) =>
        {
            if (prompt.EndsWith("first", StringComparison.Ordinal))
            {
                firstEntered.TrySetResult();
                return first.Task;
            }
            secondEntered.TrySetResult();
            var id = run!.Snapshot.Tasks.Single().Id;
            StringAssert.Contains(prompt, id.ToString("D"));
            return Task.FromResult(System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new { key = "second", title = "second", brief = "follow-up", role = "Worker", readOnly = false,
                    files = new[] { "b.txt" }, dependsOn = new[] { id.ToString("D") } }
            }));
        }, (call, started, _) =>
        {
            var agent = Guid.NewGuid();
            started(agent);
            return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed,
                call.Reviewer ? """{"decision":"accepted","feedback":"Verified"}""" : "Result: complete", 10));
        });
        run.Submit("first");
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        run.Submit("second");
        Assert.IsFalse(secondEntered.Task.IsCompleted);
        first.TrySetResult(Plan("first", "a.txt"));
        await run.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(secondEntered.Task.IsCompleted);
        Assert.AreEqual(run.Snapshot.Tasks[0].Id, run.Snapshot.Tasks[1].Dependencies.Single());
        Assert.IsTrue(run.Snapshot.Tasks.All(row => row.Status == LeadTaskStatus.Accepted));
    }

    [TestMethod]
    public async Task StopWhileWaitingForLeaseRequeuesWithoutDispatchAndResumeRetries()
    {
        var entered = new TaskCompletionSource();
        var leased = false;
        var dispatches = 0;
        var snapshot = new LeadSnapshot(new LeadSettings(Profile, Profile));
        var services = ((Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>>)((turn, _) =>
            Task.FromResult(new LeadSupervisorReport(TurnStatus.Completed, LeadPlan.Parse(Plan("task", "x.txt"), (turn.Request.Id, turn.Existing)), "Delegated"))),
            (Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>>)((call, started, _) =>
            {
                dispatches++;
                var agent = Guid.NewGuid();
                started(agent);
                return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed,
                    call.Reviewer ? """{"decision":"accepted","feedback":"Verified"}""" : "Result: done", 10));
            }), (Func<LeadSnapshot, Task>)(_ => Task.CompletedTask),
            (Func<CancellationToken, Task<IDisposable>>)(async token =>
            {
                entered.TrySetResult();
                if (!leased)
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                return new EmptyLease();
            }));
        var run = new LeadCoordinator(snapshot, services, CancellationToken.None);
        run.Submit("task");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var paused = run.StopAsync();
        await paused.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(run.CanDetach);
        Assert.IsTrue(run.Snapshot.PausedCleanly);
        Assert.AreEqual(0, dispatches);
        Assert.AreEqual(LeadTaskStatus.Queued, run.Snapshot.Tasks.Single().Status);
        leased = true;
        run.Configure(snapshot.Settings);
        await run.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(2, dispatches);
        Assert.AreEqual(LeadTaskStatus.Accepted, run.Snapshot.Tasks.Single().Status);
    }

    [TestMethod]
    public async Task StopDuringReviewQueuesRevisionForResume()
    {
        var entered = new TaskCompletionSource();
        var answer = new TaskCompletionSource<LeadWorkerReport>();
        var reviews = 0;
        var run = Run((_, _) => Task.FromResult(Plan("repair", "a.txt")),
            (call, started, _) =>
            {
                var agent = Guid.NewGuid();
                started(agent);
                if (call.Reviewer && ++reviews == 1)
                {
                    entered.TrySetResult();
                    return answer.Task;
                }
                return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed,
                    call.Reviewer ? """{"decision":"accepted","feedback":"Verified"}""" : "Result: done", 10));
            });
        run.Submit("repair");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var paused = run.StopAsync();
        answer.TrySetResult(new LeadWorkerReport(Guid.NewGuid(), TurnStatus.Completed,
            """{"decision":"revise","feedback":"Repair"}""", 10));
        await paused.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(run.CanDetach);
        Assert.IsTrue(run.Snapshot.PausedCleanly);
        Assert.AreEqual(LeadTaskStatus.Queued, run.Snapshot.Tasks.Single().Status);
        Assert.AreEqual(1, run.Snapshot.Tasks.Single().Revisions);
        run.Configure(run.Snapshot.Settings);
        await run.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(LeadTaskStatus.Accepted, run.Snapshot.Tasks.Single().Status);
    }

    [TestMethod]
    public void AliasedAndUnresolvedScopesConflictConservatively()
    {
        using var folder = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(folder.Path, "src"));
        Directory.CreateDirectory(Path.Combine(folder.Path, "tests"));
        File.WriteAllText(Path.Combine(folder.Path, "src", "a.txt"), "data");
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(folder.Path, "alias"), Path.Combine(folder.Path, "src"));
        }
        var first = new LeadTaskEntry(Guid.NewGuid(), "A", "A") { Files = ["src/a.txt"] };
        var other = new LeadTaskEntry(Guid.NewGuid(), "B", "B") { Files = ["alias/a.txt"] };
        Assert.IsTrue(LeadPlan.Conflicts(first, other, folder.Path));
        Assert.IsTrue(LeadPlan.Conflicts(first, other with { Files = ["missing"] }, folder.Path));
        Assert.IsFalse(LeadPlan.Conflicts(first, other with { Files = ["tests"] }, folder.Path));
    }

    [TestMethod]
    public async Task DirectParentTurnWaitsForWorkerAndIndependentReviewWithoutDispatchingAnotherWorker()
    {
        var workerEntered = new TaskCompletionSource();
        var workerRelease = new TaskCompletionSource();
        var reviewerEntered = new TaskCompletionSource();
        var reviewerRelease = new TaskCompletionSource();
        var directEntered = new TaskCompletionSource();
        var workerCalls = 0;
        var supervisorCalls = 0;
        var snapshot = new LeadSnapshot(new LeadSettings(Profile, Profile));
        var supervise = (Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>>)((turn, _) =>
        {
            supervisorCalls++;
            if (turn.Request.Prompt == "direct")
            {
                directEntered.TrySetResult();
                Assert.AreEqual(PermissionMode.AcceptEdits, turn.Request.Mode);
                return Task.FromResult(new LeadSupervisorReport(TurnStatus.Completed, null, "Direct result"));
            }
            var tasks = LeadPlan.Parse(Plan("first", "a.txt"), (turn.Request.Id, turn.Existing));
            return Task.FromResult(new LeadSupervisorReport(TurnStatus.Completed, tasks, "Delegated"));
        });
        var execute = (Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>>)(async (call, started, _) =>
        {
            workerCalls++;
            var id = Guid.NewGuid();
            started(id);
            (call.Reviewer ? reviewerEntered : workerEntered).TrySetResult();
            await (call.Reviewer ? reviewerRelease : workerRelease).Task;
            return new LeadWorkerReport(id, TurnStatus.Completed,
                call.Reviewer ? """{"decision":"accepted","feedback":"Verified"}""" : "Result: done", 20);
        });
        var services = (supervise, execute, (Func<LeadSnapshot, Task>)(_ => Task.CompletedTask),
            (Func<CancellationToken, Task<IDisposable>>)(_ => Task.FromResult<IDisposable>(new EmptyLease())));
        var run = new LeadCoordinator(snapshot, services, CancellationToken.None);
        run.Submit("delegate");
        await workerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        run.Submit("direct", PermissionMode.AcceptEdits, Profile);
        Assert.IsFalse(directEntered.Task.IsCompleted);
        workerRelease.TrySetResult();
        await reviewerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsFalse(directEntered.Task.IsCompleted);
        reviewerRelease.TrySetResult();
        await run.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(directEntered.Task.IsCompleted);
        Assert.AreEqual(2, supervisorCalls);
        Assert.AreEqual(2, workerCalls);
        Assert.HasCount(1, run.Snapshot.Tasks);
        Assert.IsTrue(run.Snapshot.Requests.Last().Direct);
    }

    [TestMethod]
    public async Task IndependentRequestWorksWhenAnotherTaskBlocked()
    {
        var calls = new List<LeadWorkerCall>();
        var run = Run((prompt, _) => Task.FromResult(prompt.EndsWith("first", StringComparison.Ordinal) ?
            Plan("first", "first.txt") : Plan("second", "second.txt")),
            (call, started, _) =>
            {
                calls.Add(call);
                var agent = Guid.NewGuid();
                started(agent);
                var result = call.Reviewer
                    ? call.Task.Title == "first" ? """{"decision":"blocked","feedback":"Choose a width"}"""
                        : """{"decision":"accepted","feedback":"Verified"}"""
                    : "Result: done";
                return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed, result, 30));
            });
        run.Submit("first");
        await run.WaitAsync();
        run.Submit("second");
        await run.WaitAsync();
        Assert.AreEqual(LeadTaskStatus.Blocked, run.Snapshot.Tasks[0].Status);
        Assert.AreEqual(LeadTaskStatus.Accepted, run.Snapshot.Tasks[1].Status);
        Assert.HasCount(4, calls);
        Assert.IsTrue(calls[1].Reviewer);
        Assert.AreNotEqual(calls[0].Task.AgentId, run.Snapshot.Tasks[0].ReviewerId);
    }

    [TestMethod]
    public async Task ThreeRevisionsAndUnknownContextReplaceAgents()
    {
        var calls = new List<LeadWorkerCall>();
        var run = Run((_, _) => Task.FromResult(Plan("repair", "a.txt")),
            (call, started, _) =>
            {
                calls.Add(call);
                var agent = call.Resume ?? Guid.NewGuid();
                started(agent);
                var text = call.Reviewer ? """{"decision":"revise","feedback":"Repair failing check"}""" : "Result: attempted";
                return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed, text, null));
            });
        run.Submit("repair");
        await run.WaitAsync();
        var row = run.Snapshot.Tasks.Single();
        Assert.AreEqual(3, row.Revisions);
        Assert.AreEqual(LeadTaskStatus.Blocked, row.Status);
        Assert.HasCount(3, row.RetiredAgents);
        Assert.HasCount(8, calls);
        Assert.IsTrue(calls.Where(call => !call.Reviewer).All(call => call.Resume is null));
        Assert.IsTrue(calls.All(call => call.Profile == Profile));
        await run.StopAsync();
        Assert.IsTrue(run.CanDetach);
        Assert.IsTrue(run.Snapshot.PausedCleanly);
        Assert.AreEqual(LeadTaskStatus.Blocked, run.Snapshot.AsInterrupted().Tasks.Single().Status);
    }

    [TestMethod]
    public async Task MeasuredContextBelowLimitReusesWorker()
    {
        var reviews = 0;
        Guid? resumed = null;
        var run = Run((_, _) => Task.FromResult(Plan("repair", "a.txt")),
            (call, started, _) =>
            {
                var agent = call.Resume ?? Guid.NewGuid();
                started(agent);
                if (!call.Reviewer && call.Resume is not null)
                {
                    resumed = call.Resume;
                }
                var text = call.Reviewer ? ++reviews == 1 ? """{"decision":"revise","feedback":"Repair"}"""
                    : """{"decision":"accepted","feedback":"Verified"}""" : "Result: done";
                return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed, text, 70));
            });
        run.Submit("repair");
        await run.WaitAsync();
        var row = run.Snapshot.Tasks.Single();
        Assert.AreEqual(LeadTaskStatus.Accepted, row.Status);
        Assert.AreEqual(row.AgentId, resumed);
        Assert.HasCount(0, row.RetiredAgents);
    }

    [TestMethod]
    public async Task StopLetsWorkerFinishWithoutStartingReview()
    {
        var completion = new TaskCompletionSource<LeadWorkerReport>();
        var worker = Guid.NewGuid();
        var reviews = 0;
        var run = Run((_, _) => Task.FromResult(Plan("repair", "a.txt")),
            (call, started, _) =>
            {
                if (call.Reviewer)
                {
                    reviews++;
                    return Task.FromResult(new LeadWorkerReport(Guid.NewGuid(), TurnStatus.Completed,
                        """{"decision":"accepted","feedback":"Verified"}""", 10));
                }
                started(worker);
                return completion.Task;
            });
        run.Submit("repair");
        var paused = run.StopAsync();
        Assert.IsFalse(paused.IsCompleted);
        Assert.IsFalse(run.CanDetach);
        completion.SetResult(new LeadWorkerReport(worker, TurnStatus.Completed, "Result: done", 10));
        await paused;
        Assert.IsTrue(run.CanDetach);
        Assert.IsTrue(run.Snapshot.PausedCleanly);
        Assert.AreEqual(0, reviews);
        Assert.AreEqual(LeadTaskStatus.Review, run.Snapshot.Tasks.Single().Status);
        var serialized = System.Text.Json.JsonSerializer.Serialize(run.Snapshot);
        var recovered = System.Text.Json.JsonSerializer.Deserialize<LeadSnapshot>(serialized)!.AsInterrupted();
        Assert.AreEqual(LeadTaskStatus.Review, recovered.Tasks.Single().Status);
        var resumed = Run((_, _) => throw new InvalidOperationException("Planning must not repeat"), (call, started, _) =>
        {
            Assert.IsTrue(call.Reviewer);
            reviews++;
            var agent = Guid.NewGuid();
            started(agent);
            return Task.FromResult(new LeadWorkerReport(agent, TurnStatus.Completed,
                """{"decision":"accepted","feedback":"Verified"}""", 10));
        }, recovered);
        resumed.Configure(recovered.Settings);
        await resumed.WaitAsync();
        Assert.AreEqual(1, reviews);
        Assert.AreEqual(LeadTaskStatus.Accepted, resumed.Snapshot.Tasks.Single().Status);
    }

    [TestMethod]
    public async Task FailedPlanningCanPauseAndDetachWithoutLosingTheError()
    {
        var run = Run((_, _) => Task.FromResult("not a plan"), (_, _, _) => throw new InvalidOperationException("Never dispatch"));
        run.Submit("bad request");
        await run.WaitAsync();
        Assert.IsNotNull(run.Snapshot.Requests.Single().Error);
        await run.StopAsync();
        Assert.IsTrue(run.CanDetach);
        Assert.IsTrue(run.Snapshot.PausedCleanly);
        Assert.AreEqual(run.Snapshot.Requests.Single().Error, run.Snapshot.AsInterrupted().Requests.Single().Error);
    }

    [TestMethod]
    public void RestartMarksActiveRowsInterruptedWithoutDispatch()
    {
        var task = new LeadTaskEntry(Guid.NewGuid(), "A", "A") { Status = LeadTaskStatus.Running };
        var request = new LeadRequestEntry(Guid.NewGuid(), "A");
        var snapshot = new LeadSnapshot(new LeadSettings(Profile, Profile)) { Tasks = [task], Requests = [request] };
        var interrupted = (snapshot with { Enabled = false }).AsInterrupted();
        Assert.IsFalse(interrupted.Enabled);
        Assert.AreEqual(LeadTaskStatus.Blocked, interrupted.Tasks[0].Status);
        Assert.IsFalse(interrupted.Requests[0].Planning);
        Assert.IsNotNull(interrupted.Requests[0].Error);
    }

    private static LeadCoordinator Run(Func<string, CancellationToken, Task<string>> plan,
        Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>> execute, LeadSnapshot? snapshot = null)
    {
        snapshot ??= new LeadSnapshot(new LeadSettings(Profile, Profile));
        var supervise = (Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>>)(async (turn, token) =>
        {
            var text = await plan(LeadPrompts.Supervisor(turn.Request.Prompt, turn.Existing), token);
            var tasks = LeadPlan.Parse(text, (turn.Request.Id, turn.Existing));
            return new LeadSupervisorReport(TurnStatus.Completed, tasks, "Delegated");
        });
        var services = (supervise, execute, (Func<LeadSnapshot, Task>)(_ => Task.CompletedTask),
            (Func<CancellationToken, Task<IDisposable>>)(_ => Task.FromResult<IDisposable>(new EmptyLease())));
        return new LeadCoordinator(snapshot, services, CancellationToken.None);
    }

    private sealed class EmptyLease : IDisposable { public void Dispose() { } }

    private static string Plan(string title, string file) => System.Text.Json.JsonSerializer.Serialize(new[]
    {
        new { key = "work", title, brief = "Work within the scope", role = "Worker", readOnly = false,
            files = new[] { file }, dependsOn = Array.Empty<string>() }
    });
}
