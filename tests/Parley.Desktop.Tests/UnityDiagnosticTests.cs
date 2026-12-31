using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.UnityDiagnostics;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class UnityDiagnosticTests
{
    [TestMethod]
    public async Task PlanAllowsOnlyTypedReadsAndApprovedPlayStop()
    {
        using var fixture = new Fixture();
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var access = new UnityDiagnosticAccess(target);
        var tools = new UnityDiagnosticTools(fixture.Client, access, owner);
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(owner, registry, tools) { DiagnosticGrant = tools.Bind(registry) };
        var sink = new Sink();
        Assert.HasCount(5, policy.AdvertisedTools(PermissionMode.Plan));
        Assert.IsTrue(policy.AdvertisedTools(PermissionMode.Plan).All(tool => tool.Effect is ToolEffect.Read or ToolEffect.Diagnostic));

        var status = await policy.DispatchAsync(new ToolCall("status", UnityDiagnosticTools.Status, "{}"), (PermissionMode.Plan, sink), CancellationToken.None);
        Assert.IsFalse(status.IsError);
        var performance = await policy.DispatchAsync(new ToolCall("performance", UnityDiagnosticTools.Performance, "{}"),
            (PermissionMode.Plan, sink), CancellationToken.None);
        Assert.IsFalse(performance.IsError);
        var profiler = await policy.DispatchAsync(new ToolCall("profiler", UnityDiagnosticTools.Profiler, """{"frame":7,"thread":2,"limit":50}"""),
            (PermissionMode.Plan, sink), CancellationToken.None);
        Assert.IsFalse(profiler.IsError);
        StringAssert.Contains(fixture.Processes.Requests.Last().Arguments[^1], "GetRawFrameDataView(7, 2)");
        StringAssert.Contains(fixture.Processes.Requests.Last().Arguments[^1], "System.Math.Min(samples.Count, 50)");
        Assert.AreEqual(0, sink.Approvals);
        sink.Allow = false;
        var denied = await policy.DispatchAsync(new ToolCall("denied", UnityDiagnosticTools.Play, "{}"), (PermissionMode.Plan, sink), CancellationToken.None);
        Assert.IsTrue(denied.IsError);
        Assert.AreEqual(0, fixture.Processes.Effects);
        sink.Allow = true;
        var played = await policy.DispatchAsync(new ToolCall("play", UnityDiagnosticTools.Play, "{}"), (PermissionMode.Plan, sink), CancellationToken.None);
        Assert.IsFalse(played.IsError);
        var stopped = await policy.DispatchAsync(new ToolCall("stop", UnityDiagnosticTools.Stop, "{}"), (PermissionMode.AcceptEdits, sink), CancellationToken.None);
        Assert.IsFalse(stopped.IsError);
        Assert.AreEqual(3, sink.Approvals);
        Assert.AreEqual(2, fixture.Processes.Effects);
        var script = fixture.Processes.Requests.Last().Arguments[^1];
        StringAssert.Contains(script, "process.Id != 123");
        StringAssert.Contains(script, "StartTime.ToUniversalTime().Ticks != 123456L");
        StringAssert.Contains(script, "UnityEditor.EditorApplication.isPlaying = false");
        Assert.IsTrue(fixture.Processes.Requests.All(request => request.FileName == target.Cli.Path &&
            request.WorkingDirectory == target.Root && request.Environment["UNITY_PROJECT_PATH"] == target.Root));
    }

    [TestMethod]
    [DataRow("{}", false)]
    [DataRow("""{"frame":7}""", true)]
    [DataRow("""{"frame":7,"thread":2,"limit":50}""", true)]
    [DataRow("""{"frame":7,"thread":64}""", false)]
    [DataRow("""{"frame":7,"limit":51}""", false)]
    [DataRow("""{"frame":-1}""", false)]
    [DataRow("""{"frame":1.5}""", false)]
    [DataRow("""{"frame":1e0}""", false)]
    [DataRow("""{"frame":"1"}""", false)]
    [DataRow("""{"frame":1,"frame":2}""", false)]
    [DataRow("""{"frame":1,"code":"return 1;"}""", false)]
    [DataRow("""{"frame":1,"path":"/other"}""", false)]
    [DataRow("""{"\uD800":0,"frame":0}""", false)]
    public async Task ProfilerInputIsStrict(string json, bool valid)
    {
        using var fixture = new Fixture();
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var tools = new UnityDiagnosticTools(fixture.Client, new UnityDiagnosticAccess(target), owner);
        Assert.AreEqual(valid, tools.ValidateArguments(new ToolCall("frame", UnityDiagnosticTools.Profiler, json)));
        Assert.IsFalse(tools.ValidateArguments(new ToolCall("eval", "eval", "{}")));
        Assert.IsFalse(tools.ValidateArguments(new ToolCall("play", UnityDiagnosticTools.Play, """{"project":"elsewhere"}""")));
    }

    [TestMethod]
    [DataRow("revoke")]
    [DataRow("restart")]
    [DataRow("other-port")]
    [DataRow("binary")]
    [DataRow("cancel")]
    [DataRow("takeover")]
    public async Task PlayNeverStartsAfterAuthorityChangesDuringApprovedPreflight(string change)
    {
        using var fixture = new Fixture();
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        using var caller = new CancellationTokenSource();
        var access = new UnityDiagnosticAccess(target);
        var tools = new UnityDiagnosticTools(fixture.Client, access, owner);
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(owner, registry, tools) { DiagnosticGrant = tools.Bind(registry) };
        var sink = new Sink();
        SessionAccess? replacement = null;
        fixture.Processes.BeforeIdentity = async () =>
        {
            switch (change)
            {
                case "revoke": access.Revoke(); break;
                case "restart": fixture.Processes.StartTicks++; break;
                case "other-port": fixture.Processes.ResponsePort++; break;
                case "binary": await File.AppendAllTextAsync(fixture.Cli, "changed"); break;
                case "cancel": caller.Cancel(); break;
                case "takeover": replacement = await fixture.Persistence.TakeoverAsync(owner.ActiveLease!, CancellationToken.None); break;
            }
        };

        try
        {
            var call = new ToolCall("play", UnityDiagnosticTools.Play, "{}");
            var dispatch = policy.DispatchAsync(call, (PermissionMode.Plan, sink), caller.Token).AsTask();
            if (change == "cancel")
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => dispatch);
            }
            else
            {
                Assert.IsTrue((await dispatch).IsError);
            }

            Assert.AreEqual(1, sink.Approvals);
            Assert.AreEqual(0, fixture.Processes.Effects);
        }
        finally
        {
            if (replacement is not null)
            {
                await replacement.DisposeAsync();
            }
        }
    }

    [TestMethod]
    [DataRow("ambiguous")]
    [DataRow("wrong-project")]
    [DataRow("remote-host")]
    [DataRow("oversize")]
    public async Task DiscoveryFailsClosed(string failure)
    {
        using var fixture = new Fixture();
        fixture.Processes.Failure = failure;
        Assert.IsNull(await fixture.DiscoverAsync());
        Assert.AreEqual(0, fixture.Processes.Effects);
    }

    [TestMethod]
    public async Task FinalProcessAdmissionRejectsRevocationAndSameSizePreservedTimeReplacement()
    {
        using var fixture = new Fixture();
        File.SetLastWriteTimeUtc(fixture.Cli, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var runner = new UnityCliProcess(fixture.Processes, fixture.Processes);
        var access = new UnityDiagnosticAccess(target);
        var lifetime = new UnityDiagnosticLifetime();
        var before = fixture.Processes.Requests.Count;
        string[] arguments = ["command", "eval", "unreachable fixture"];
        var admission = new UnityDiagnosticAdmission((owner, access, lifetime), (UnityDiagnosticTools.Status, null,
            CancellationToken.None, CancellationToken.None));
        fixture.Processes.BeforePrepare = access.Revoke;
        Assert.IsNull(await runner.RunAsync((target.Cli, target.Root, arguments), admission, CancellationToken.None));
        Assert.AreEqual(before, fixture.Processes.Requests.Count);

        var replacement = new UnityDiagnosticAccess(target);
        admission = new UnityDiagnosticAdmission((owner, replacement, lifetime), (UnityDiagnosticTools.Status, null,
            CancellationToken.None, CancellationToken.None));
        fixture.Processes.BeforePrepare = () =>
        {
            var time = File.GetLastWriteTimeUtc(fixture.Cli);
            var length = new FileInfo(fixture.Cli).Length;
            File.WriteAllText(fixture.Cli, "fake executablE");
            File.SetLastWriteTimeUtc(fixture.Cli, time);
            Assert.AreEqual(time, File.GetLastWriteTimeUtc(fixture.Cli));
            Assert.AreEqual(length, new FileInfo(fixture.Cli).Length);
        };
        Assert.IsNull(await runner.RunAsync((target.Cli, target.Root, arguments), admission, CancellationToken.None));
        Assert.AreEqual(before, fixture.Processes.Requests.Count);
    }

    [TestMethod]
    public async Task MalformedSurrogateActuallyDispatchesAsATypedRefusal()
    {
        using var fixture = new Fixture();
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var tools = new UnityDiagnosticTools(fixture.Client, new UnityDiagnosticAccess(target), owner);
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(owner, registry, tools) { DiagnosticGrant = tools.Bind(registry) };
        var before = fixture.Processes.Requests.Count;
        var call = new ToolCall("invalid", UnityDiagnosticTools.Profiler, """{"\uD800":0,"frame":0}""");
        var result = await policy.DispatchAsync(call, (PermissionMode.Plan, new Sink()), CancellationToken.None);
        Assert.IsTrue(result.IsError);
        Assert.AreEqual(before, fixture.Processes.Requests.Count);
    }

    [TestMethod]
    public async Task TakeoverCannotPassPreparedStartAndDoesNotWaitForChildDrain()
    {
        using var fixture = new Fixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var tools = new UnityDiagnosticTools(fixture.Client, new UnityDiagnosticAccess(target), owner);
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(owner, registry, tools) { DiagnosticGrant = tools.Bind(registry) };
        using var releaseStart = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDrain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Processes.BeforeStart = () =>
        {
            entered.TrySetResult();
            if (!releaseStart.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException();
            }
        };
        fixture.Processes.EffectWait = releaseDrain;
        var call = new ToolCall("play", UnityDiagnosticTools.Play, "{}");
        var dispatch = Task.Run(async () => await policy.DispatchAsync(call, (PermissionMode.Plan, new Sink()), token), token);
        SessionAccess? replacement = null;
        try
        {
            await entered.Task.WaitAsync(token);
            var locks = new AdmissionProbeLocks();
            var second = new ChatPersistence(fixture.Root, locks);
            var takeover = second.TakeoverAsync(owner.ActiveLease!, token);
            await locks.Waiting.Task.WaitAsync(token);
            Assert.IsFalse(takeover.IsCompleted);
            releaseStart.Set();
            replacement = await takeover.WaitAsync(token);
            Assert.IsTrue(replacement.IsWritable);
            Assert.IsFalse(dispatch.IsCompleted);
            releaseDrain.SetResult();
            Assert.IsTrue((await dispatch.WaitAsync(token)).IsError);
            Assert.AreEqual(1, fixture.Processes.Effects);
        }
        finally
        {
            releaseStart.Set();
            releaseDrain.TrySetResult();
            if (replacement is not null)
            {
                await replacement.DisposeAsync();
            }
        }
    }

    [TestMethod]
    public async Task ActualCallerCancellationPreventsLaunchBeforeLinkedOperationCallback()
    {
        using var fixture = new Fixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var caller = new CancellationTokenSource();
        using var unblock = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration blocker = default;
        Task? cancellation = null;
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        await using var owner = await fixture.OpenAsync();
        var tools = new UnityDiagnosticTools(fixture.Client, new UnityDiagnosticAccess(target), owner);
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(owner, registry, tools) { DiagnosticGrant = tools.Bind(registry) };
        fixture.Processes.BeforeIdentity = async () =>
        {
            blocker = caller.Token.Register(() =>
            {
                entered.TrySetResult();
                if (!unblock.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException();
                }
            });
            cancellation = Task.Run(caller.Cancel);
            await entered.Task.WaitAsync(timeout.Token);
        };
        var backend = new CallerBackend(caller.Token);
        await using var agent = new AgentSession(backend, new ApprovingHost(), owner.CreateBinding());
        var request = new TurnRequest("diagnostic", owner.Metadata.CreateContext(), PermissionMode.Plan)
        {
            ToolPolicy = policy, Execution = new TurnExecutionOptions { ToolDeadline = TimeSpan.FromSeconds(12) }
        };
        try
        {
            var finished = await agent.RunTurnAsync(request, timeout.Token);
            Assert.AreEqual(TurnStatus.Completed, finished.Status);
            Assert.IsTrue(backend.CancellationObserved);
            Assert.IsTrue(caller.IsCancellationRequested);
            Assert.AreEqual(0, fixture.Processes.Effects);
            Assert.IsFalse(cancellation!.IsCompleted);
        }
        finally
        {
            unblock.Set();
            if (cancellation is not null)
            {
                await cancellation.WaitAsync(timeout.Token);
            }
            blocker.Dispose();
        }
    }

    [TestMethod]
    public void UnityRootRejectsDotSegmentsBeforeCanonicalization()
    {
        using var fixture = new Fixture();
        Assert.AreEqual(fixture.Root, UnityDiagnosticPaths.ProjectRoot(fixture.Root));
        Assert.IsNull(UnityDiagnosticPaths.ProjectRoot(fixture.Root + Path.DirectorySeparatorChar + "Assets" + Path.DirectorySeparatorChar + ".."));
    }

    [TestMethod]
    public void RuntimeControlsCannotBeRemembered()
    {
        var call = (UnityDiagnosticTools.Play, (string?)"{}");
        ToolAllowRule[] rules = [new(UnityDiagnosticTools.Play, null)];
        Assert.IsNull(ToolAllowRuleSuggestion.Suggest(call, "/project"));
        Assert.IsFalse(ToolAllowRuleMatcher.Matches(rules, call, "/project"));
    }

    [TestMethod]
    public async Task ChatCatalogIsDefaultOffAndRotatesCodexWhenConsentChanges()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(() => VerifyChatAsync(timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyChatAsync(CancellationToken token)
    {
        using var fixture = new Fixture();
        var services = new NoServices();
        var configurationService = new ProjectConfigurations(fixture.Root, services, services);
        var configuration = await configurationService.LoadAsync(fixture.Root, token);
        var profile = new BackendProfile(BackendKind.Codex);
        var saved = await fixture.Persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var owner = await fixture.Persistence.AcquireAsync(saved, token);
        var backend = new CatalogBackend();
        await using var chat = new ProjectChat((fixture.Root, saved, fixture.Persistence), owner,
            (_ => backend, configurationService, configuration)) { UnityDiagnosticsClient = fixture.Client };
        var submission = new ChatSubmission("Check Unity", profile, PermissionMode.Plan);
        Assert.IsTrue(chat.Start(submission, token));
        await WaitForChatAsync(chat, token);
        Assert.IsFalse(chat.Session.AppliedUnityDiagnostics);
        Assert.IsFalse(backend.Catalogs[0].Any(tool => UnityDiagnosticTools.Owns(tool.Name)));
        var first = chat.Session.ActiveRuntime;

        var target = await chat.PrepareUnityDiagnosticsAsync(PermissionMode.Plan, token);
        Assert.IsNotNull(target);
        chat.SetUnityDiagnosticConsent(target, true);
        chat.ApplyBackgroundTasks([new BackgroundTask("fixture", "local_agent", "Keep working")]);
        Assert.IsTrue(chat.RestartsBackend(submission));
        Assert.IsTrue(chat.Start(submission, token));
        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }
        Assert.AreEqual(TurnStatus.Failed, chat.LastTurnStatus);
        Assert.IsTrue(chat.HasBackgroundWork);
        Assert.AreEqual(0, backend.Disposals);
        Assert.AreEqual(first, chat.Session.ActiveRuntime);
        var approved = submission with { AllowBackgroundRestart = true };
        Assert.IsTrue(chat.Start(approved, token));
        await WaitForChatAsync(chat, token);
        Assert.AreEqual(1, backend.Disposals);
        Assert.IsFalse(chat.HasBackgroundWork);
        Assert.IsTrue(chat.Session.AppliedUnityDiagnostics);
        Assert.AreNotEqual(first, chat.Session.ActiveRuntime);
        Assert.AreEqual(5, backend.Catalogs[1].Count(tool => UnityDiagnosticTools.Owns(tool.Name)));
        var second = chat.Session.ActiveRuntime;
        chat.SetUnityDiagnosticConsent(target, false);
        Assert.IsTrue(chat.Start(submission, token));
        await WaitForChatAsync(chat, token);
        Assert.IsFalse(chat.Session.AppliedUnityDiagnostics);
        Assert.AreNotEqual(second, chat.Session.ActiveRuntime);
        Assert.IsFalse(backend.Catalogs[2].Any(tool => UnityDiagnosticTools.Owns(tool.Name)));
        return true;
    }

    [TestMethod]
    public async Task FailedRetiredNativeRuntimeJoinRevokesDiagnosticToolsAndCannotSendAgain()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await DialogTests.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var services = new NoServices();
            var configurations = new ProjectConfigurations(fixture.Root, services, services);
            var configuration = await configurations.LoadAsync(fixture.Root, token);
            var profile = new BackendProfile(BackendKind.Codex);
            var options = new ChatOptions { Planning = PlanningStyle.ProposalReview };
            var saved = (await fixture.Persistence.CreateAsync(profile, token, (configuration.Skills, false, true))) with { AppliedUnityDiagnostics = true };
            var backend = new ThrowingDiscardBackend();
            var creations = 0;
            // The backend is a pure test double, so the fixture can release its
            // exact lease after verifying production quarantine retained it.
            await using var owner = await fixture.Persistence.AcquireAsync(saved, token);
            var chat = new ProjectChat((fixture.Root, saved, fixture.Persistence), owner,
                (_ => { creations++; return backend; }, configurations, configuration)) { UnityDiagnosticsClient = fixture.Client };
            var target = await chat.PrepareUnityDiagnosticsAsync(PermissionMode.Plan, token);
            Assert.IsNotNull(target);
            chat.SetUnityDiagnosticConsent(target, true);
            Assert.IsTrue(chat.Start(new ChatSubmission("Plan", profile, PermissionMode.Plan) { Options = options }, token));
            while (chat.Approval is null && chat.IsRunning)
                await Task.Delay(10, token);
            var pending = chat.Approval;
            Assert.IsNotNull(pending);
            Assert.IsNotNull(backend.Request);
            Assert.IsTrue(backend.Request.ToolPolicy!.AdvertisedTools(PermissionMode.Plan).Any(tool => tool.Name == UnityDiagnosticTools.Play));
            Assert.IsTrue(chat.Start(new ChatSubmission("Queued edit", profile, PermissionMode.AcceptEdits), token));
            Assert.IsTrue(chat.DiscardNativeProposalReview(pending));
            while (chat.IsRunning)
                await Task.Delay(10, token);
            Assert.AreEqual(1, backend.Disposals);
            Assert.IsFalse(chat.CanSend);
            Assert.AreEqual(ProjectStatus.Error, chat.Status);
            Assert.AreEqual(1, chat.QueuedCount);
            var calls = fixture.Processes.Requests.Count;
            var sink = new Sink();
            var refused = await backend.Request.ToolPolicy.DispatchAsync(new ToolCall("late-play", UnityDiagnosticTools.Play, "{}"),
                (PermissionMode.Plan, sink), token);
            Assert.IsTrue(refused.IsError);
            Assert.AreEqual(calls, fixture.Processes.Requests.Count);
            Assert.AreEqual(0, fixture.Processes.Effects);
            Assert.IsFalse(chat.Start(new ChatSubmission("New edit", profile, PermissionMode.AcceptEdits), token));
            await chat.SendPendingAsync(chat.Outbox.Items.Single(item => item.Submission.Prompt == "Queued edit"), () => Task.FromResult(true));
            Assert.AreEqual(1, creations);
            Assert.AreEqual(1, backend.Turns);
            Assert.AreEqual(1, chat.QueuedCount);
            chat.ClearQueue();
            Assert.IsTrue(chat.PreventRetirement);
            Assert.IsTrue(chat.RetiredRuntimeQuarantined);
            var cache = new ProjectChatCache();
            cache.Add(chat);
            var otherChats = new List<ProjectChat>();
            try
            {
                for (var index = 0; index < 4; index++)
                {
                    var other = await fixture.Persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
                    var otherChat = new ProjectChat((fixture.Root, other, fixture.Persistence), await fixture.Persistence.AcquireAsync(other, token),
                        (_ => throw new InvalidOperationException(), configurations, configuration));
                    Assert.IsTrue(otherChat.CanSend);
                    otherChats.Add(otherChat);
                    cache.Add(otherChat);
                }
                Assert.IsFalse(cache.TakeEvictions((Guid?)null).Contains(chat));
                Assert.AreSame(chat, cache.Find(chat.Session.Id));
                await Assert.ThrowsExactlyAsync<AgentBackendException>(() => chat.DisposeAsync().AsTask());
                await Assert.ThrowsExactlyAsync<AgentBackendException>(() => chat.DisposeAsync().AsTask());
                Assert.AreEqual(1, backend.Disposals);
                Assert.AreEqual(owner.Metadata.Id, chat.Session.ActiveRuntime);
                await owner.EnsureWritableAsync(token);
                var fresh = new ChatPersistence(fixture.Root, new OperatingSystemSessionFileLocks());
                var reopening = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.AcquireAsync(chat.Session, token));
                Assert.AreEqual("desktop_retired_runtime_cleanup_failed", reopening.Code);
                var takeover = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.TakeoverAsync(owner.ActiveLease!, token));
                Assert.AreEqual("desktop_retired_runtime_cleanup_failed", takeover.Code);
                Assert.IsTrue(File.Exists(Path.Combine(fixture.Root, ".parley", "sessions",
                    chat.Session.ActiveRuntime.ToString("D"), "desktop-retired-runtime.quarantine")));
            }
            finally
            {
                foreach (var other in otherChats)
                    await other.DisposeAsync();
            }
            return true;
        }, token);
    }

    [TestMethod]
    public async Task DurableRetirementMarkerStopsFreshOpenAndTakeoverWithoutInstanceLatch()
    {
        using var fixture = new Fixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var saved = await fixture.Persistence.CreateAsync(new BackendProfile(BackendKind.Codex), token, (null, false, true));
        await using var owner = await fixture.Persistence.AcquireAsync(saved, token);
        var marker = await fixture.Persistence.MarkRetirementAsync(owner);
        var fresh = new ChatPersistence(fixture.Root, new OperatingSystemSessionFileLocks());
        try
        {
            Assert.IsFalse(ProjectChat.IsRuntimeQuarantined(saved.ActiveRuntime));
            var reopening = await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.AcquireAsync(saved, token));
            Assert.AreEqual("desktop_retired_runtime_cleanup_failed", reopening.Code);
            await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.TakeoverAsync(owner.ActiveLease!, token));
            await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fresh.DeleteHistoryAsync(saved,
                () => throw new InvalidOperationException("Unexpected removal"), token));
            await Assert.ThrowsExactlyAsync<AgentBackendException>(() => fixture.Persistence.ClearRetirementAsync(owner, Guid.NewGuid().ToString("N")));
        }
        finally
        {
            await fixture.Persistence.ClearRetirementAsync(owner, marker);
        }
        await using var competing = await fresh.AcquireAsync(saved, token);
        Assert.IsFalse(competing.IsWritable);
    }

    [TestMethod]
    public async Task RetirementIntentAndTakeoverShareExactRuntimeAdmission()
    {
        using var fixture = new Fixture();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var saved = await fixture.Persistence.CreateAsync(new BackendProfile(BackendKind.Codex), token, (null, false, true));
        await using var owner = await fixture.Persistence.AcquireAsync(saved, token);
        var markerLocks = new RetirementProbeLocks();
        var takeoverLocks = new RetirementProbeLocks();
        var marking = new ChatPersistence(fixture.Root, markerLocks);
        var competing = new ChatPersistence(fixture.Root, takeoverLocks);
        IDisposable? effect = await owner.AcquireEffectAdmissionAsync(token, token);
        string? marker = null;
        Task<string>? mark = null;
        Task<SessionAccess>? takeover = null;
        try
        {
            mark = Task.Run(() => marking.MarkRetirementAsync(owner, token));
            await markerLocks.Acquired.Task.WaitAsync(token);
            takeover = competing.TakeoverAsync(owner.ActiveLease!, token);
            await takeoverLocks.Waiting.Task.WaitAsync(token);
            Assert.IsFalse(mark.IsCompleted);
            Assert.IsFalse(takeover.IsCompleted);
            effect.Dispose();
            effect = null;
            marker = await mark.WaitAsync(token);
            var refused = await Assert.ThrowsExactlyAsync<AgentBackendException>(async () => { await takeover.WaitAsync(token); });
            Assert.AreEqual("desktop_retired_runtime_cleanup_failed", refused.Code);
            await owner.EnsureWritableAsync(token);
        }
        finally
        {
            effect?.Dispose();
            if (mark is not null && marker is null)
            {
                try { marker = await mark; }
                catch (Exception) { }
            }
            if (marker is not null)
                await marking.ClearRetirementAsync(owner, marker);
            if (takeover is { IsCompletedSuccessfully: true })
                await takeover.Result.DisposeAsync();
        }
    }

    private sealed class RetirementProbeLocks : ISessionFileLocks
    {
        private readonly OperatingSystemSessionFileLocks _locks = new();
        internal TaskCompletionSource Acquired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? TryAcquire(string path)
        {
            var handle = _locks.TryAcquire(path);
            if (Path.GetFileName(path) == "desktop-retired-runtime.quarantine.lock")
            {
                if (handle is null)
                    Waiting.TrySetResult();
                else
                    Acquired.TrySetResult();
            }
            return handle;
        }
    }

    private sealed class ThrowingDiscardBackend : IAgentBackend
    {
        internal int Disposals { get; private set; }
        internal int Turns { get; private set; }
        internal TurnRequest? Request { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Turns++;
            Request = request;
            await sink.PublishAsync(new BackendSessionStarted("retirement-fixture"), token);
            var plan = new ToolCall("plan", "ExitPlanMode", """{"plan":"# Premature prose"}""") { IsPlanReview = true };
            await sink.RequestApprovalAsync(plan, token);
        }

        public ValueTask DisposeAsync()
        {
            if (++Disposals == 1)
                throw new InvalidOperationException("Synthetic backend join failed");
            return ValueTask.CompletedTask;
        }
    }

    private static async Task WaitForChatAsync(ProjectChat chat, CancellationToken token)
    {
        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }

        Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
    }

    private sealed class NoServices : ISecretStore, IMcpTransportFactory
    {
        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask DeleteAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<IMcpTransport> ConnectAsync(McpLaunch launch, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class CatalogBackend : IAgentBackend
    {
        internal List<IReadOnlyList<ToolDefinition>> Catalogs { get; } = [];
        internal int Disposals { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Catalogs.Add(request.ToolPolicy!.ThreadTools());
            await sink.PublishAsync(new BackendSessionStarted("unity-catalog-" + Catalogs.Count), token);
            await sink.PublishAsync(new TextDelta("Done"), token);
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AdmissionProbeLocks : ISessionFileLocks
    {
        private readonly OperatingSystemSessionFileLocks _locks = new();
        internal TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable? TryAcquire(string path)
        {
            var gate = _locks.TryAcquire(path);
            if (gate is null && Path.GetFileName(path) == "session.lock")
            {
                Waiting.TrySetResult();
            }
            return gate;
        }
    }

    private sealed class ApprovingHost : ISessionHost
    {
        public ValueTask PublishAsync(SessionEvent message) => ValueTask.CompletedTask;
        public ValueTask<ApprovalDecision> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ApprovalDecision(true));
    }

    private sealed class CallerBackend(CancellationToken caller) : IAgentBackend
    {
        internal bool CancellationObserved { get; private set; }

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            try
            {
                var call = new ToolCall("play", UnityDiagnosticTools.Play, "{}");
                await request.ToolPolicy!.DispatchAsync(call, (PermissionMode.Plan, sink), caller);
            }
            catch (OperationCanceledException) when (caller.IsCancellationRequested)
            {
                CancellationObserved = true;
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Sink : IAgentSink
    {
        internal bool Allow { get; set; } = true;
        internal int Approvals { get; private set; }

        public ValueTask PublishAsync(BackendEvent message, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<ApprovalDecision> RequestApprovalAsync(ToolCall call, CancellationToken cancellationToken)
        {
            Approvals++;
            return ValueTask.FromResult(new ApprovalDecision(Allow));
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory _directory = new();
        internal string Root => _directory.Path;
        internal string Cli { get; }
        internal FakeCli Processes { get; }
        internal UnityDiagnosticClient Client { get; }
        internal ChatPersistence Persistence { get; }

        internal Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Root, "Assets"));
            Directory.CreateDirectory(Path.Combine(Root, "Packages"));
            Directory.CreateDirectory(Path.Combine(Root, "ProjectSettings"));
            File.WriteAllText(Path.Combine(Root, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0.71f1");
            Cli = Path.Combine(Root, "unity-fixture");
            File.WriteAllText(Cli, "fake executable");
            Processes = new FakeCli(Root);
            Client = new UnityDiagnosticClient(new UnityCliProcess(Processes, Processes), Cli);
            Persistence = new ChatPersistence(Root, new OperatingSystemSessionFileLocks());
        }

        internal Task<UnityEditorTarget?> DiscoverAsync() => Client.DiscoverAsync(Root, CancellationToken.None);

        internal async Task<SessionAccess> OpenAsync()
        {
            var saved = await Persistence.CreateAsync(new BackendProfile(BackendKind.Codex), CancellationToken.None);
            return await Persistence.AcquireAsync(saved, CancellationToken.None);
        }

        public void Dispose() => _directory.Dispose();
    }

    private sealed class FakeCli(string root) : IProcessRunner, ISynchronousProcessLauncher
    {
        internal List<ProcessRequest> Requests { get; } = [];
        internal int Effects { get; private set; }
        internal long StartTicks { get; set; } = 123456;
        internal int ResponsePort { get; set; } = 7800;
        internal string? Failure { get; set; }
        internal Func<Task>? BeforeIdentity { get; set; }
        internal Action? BeforePrepare { get; set; }
        internal Action? BeforeStart { get; set; }
        internal TaskCompletionSource? EffectWait { get; set; }

        public async ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken token)
        {
            if (request.Arguments[^1].Contains("return new { dataPath, pid", StringComparison.Ordinal))
            {
                var before = BeforeIdentity;
                BeforeIdentity = null;
                if (before is not null)
                {
                    await before();
                }
            }

            return Start(request, token);
        }

        public IPreparedProcessStart Prepare(ProcessRequest request)
        {
            var before = BeforePrepare;
            BeforePrepare = null;
            before?.Invoke();
            return new Prepared(this, request);
        }

        private IRunningProcess Start(ProcessRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Requests.Add(request);
            if (request.Arguments.Contains("status"))
            {
                if (Failure == "oversize")
                {
                    return new FakeRunning(new string('x', 1024 * 1024 + 1));
                }

                var project = Failure == "wrong-project" ? "/unrelated" : root;
                var instance = new { port = 7800, projectPath = project, pid = 123, state = "ready" };
                var count = Failure == "ambiguous" ? 2 : 1;
                var instances = Enumerable.Repeat(instance, count).ToArray();
                var response = new { success = true, data = new { count, partial = false, instances } };
                return new FakeRunning(JsonSerializer.Serialize(response));
            }

            var script = request.Arguments[^1];
            object payload;
            if (script.Contains("return new { dataPath, pid", StringComparison.Ordinal))
            {
                payload = new { dataPath = Path.Combine(root, "Assets"), pid = 123, startTicks = StartTicks };
            }
            else if (script.Contains("UnityEditor.EditorApplication.isPlaying = ", StringComparison.Ordinal))
            {
                Effects++;
                payload = new { requestedPlaying = true };
            }
            else
            {
                payload = new { playing = false };
            }

            var host = Failure == "remote-host" ? "10.0.0.1" : "127.0.0.1";
            var addressed = new { host, port = ResponsePort, projectPath = root };
            var result = new { success = true, result = payload };
            var data = new { command = "eval", target = addressed, result };
            var wait = script.Contains("UnityEditor.EditorApplication.isPlaying = ", StringComparison.Ordinal) ? EffectWait : null;
            return new FakeRunning(JsonSerializer.Serialize(new { success = true, data }), wait);
        }

        private sealed class Prepared(FakeCli owner, ProcessRequest request) : IPreparedProcessStart
        {
            public IRunningProcess Start(CancellationToken cancellationToken)
            {
                owner.BeforeStart?.Invoke();
                return owner.Start(request, cancellationToken);
            }
        }
    }

    private sealed class FakeRunning(string output, TaskCompletionSource? wait = null) : IRunningProcess
    {
        public Stream StandardInput { get; } = new MemoryStream();
        public Stream StandardOutput { get; } = new MemoryStream(Encoding.UTF8.GetBytes(output));
        public Stream StandardError { get; } = new MemoryStream();

        public async ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            if (wait is not null)
            {
                await wait.Task.WaitAsync(cancellationToken);
            }
            return 0;
        }

        public ValueTask TerminateAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync()
        {
            StandardOutput.Dispose();
            StandardError.Dispose();
            StandardInput.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
