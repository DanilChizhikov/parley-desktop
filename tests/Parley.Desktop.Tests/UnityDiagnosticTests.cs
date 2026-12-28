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
    public async Task FinalProcessAdmissionRejectsRevocationAndExecutableReplacement()
    {
        using var fixture = new Fixture();
        var target = await fixture.DiscoverAsync();
        Assert.IsNotNull(target);
        var runner = new UnityCliProcess(fixture.Processes);
        var access = new UnityDiagnosticAccess(target);
        var before = fixture.Processes.Requests.Count;
        string[] arguments = ["command", "eval", "unreachable fixture"];
        (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent) revoked =
            (_ => { access.Revoke(); return ValueTask.FromResult(true); }, () => access.IsActive);
        Assert.IsNull(await runner.RunAsync((target.Cli, target.Root, arguments), revoked, CancellationToken.None));
        Assert.AreEqual(before, fixture.Processes.Requests.Count);
        (Func<CancellationToken, ValueTask<bool>> Confirm, Func<bool> IsCurrent) replaced =
            (async token => { await File.AppendAllTextAsync(fixture.Cli, "changed", token); return true; }, () => true);
        Assert.IsNull(await runner.RunAsync((target.Cli, target.Root, arguments), replaced, CancellationToken.None));
        Assert.AreEqual(before, fixture.Processes.Requests.Count);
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
        Assert.IsTrue(chat.Start(submission, token));
        await WaitForChatAsync(chat, token);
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

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken token)
        {
            Catalogs.Add(request.ToolPolicy!.ThreadTools());
            await sink.PublishAsync(new BackendSessionStarted("unity-catalog-" + Catalogs.Count), token);
            await sink.PublishAsync(new TextDelta("Done"), token);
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
            Client = new UnityDiagnosticClient(new UnityCliProcess(Processes), Cli);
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

    private sealed class FakeCli(string root) : IProcessRunner
    {
        internal List<ProcessRequest> Requests { get; } = [];
        internal int Effects { get; private set; }
        internal long StartTicks { get; set; } = 123456;
        internal int ResponsePort { get; set; } = 7800;
        internal string? Failure { get; set; }
        internal Func<Task>? BeforeIdentity { get; set; }

        public async ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken token)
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
                var before = BeforeIdentity;
                BeforeIdentity = null;
                if (before is not null)
                {
                    await before();
                }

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
            return new FakeRunning(JsonSerializer.Serialize(new { success = true, data }));
        }
    }

    private sealed class FakeRunning(string output) : IRunningProcess
    {
        public Stream StandardInput { get; } = new MemoryStream();
        public Stream StandardOutput { get; } = new MemoryStream(Encoding.UTF8.GetBytes(output));
        public Stream StandardError { get; } = new MemoryStream();

        public ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken) => ValueTask.FromResult(0);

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
