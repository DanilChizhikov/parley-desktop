using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatAutoApprovalWireTests
{
    [TestMethod]
    [DataRow((int)BackendKind.Claude, 0)]
    [DataRow((int)BackendKind.Claude, 1)]
    [DataRow((int)BackendKind.Claude, 2)]
    [DataRow((int)BackendKind.Claude, 3)]
    [DataRow((int)BackendKind.Codex, 0)]
    [DataRow((int)BackendKind.Codex, 1)]
    [DataRow((int)BackendKind.OpenAi, 0)]
    [DataRow((int)BackendKind.OpenAi, 1)]
    public async Task ActualProviderWireUsesChatConsentAndKeepsSpecialRequestsManual(int kind, int consent)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await DialogTests.RunAsync(() => VerifyAsync((BackendKind)kind, consent, timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyAsync(BackendKind kind, int consent, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var handler = new ReplayHttp();
        using var http = new HttpClient(handler);
        var wire = new ConcurrentQueue<JsonObject>();
        await using var replay = new ReplayProcess(message =>
        {
            wire.Enqueue(message);
            return kind == BackendKind.Claude ? Claude(message) : Codex(message);
        });
        var factory = new BackendFactory(replay, http, null);
        var profile = new BackendProfile(kind)
        {
            Executable = Environment.ProcessPath, Endpoint = "http://127.0.0.1/v1", Model = "replay"
        };
        var configurationService = new ProjectConfigurations(folder.Path, new PreviewSecretStore(),
            new McpTransportFactory(replay, http));
        var configuration = await configurationService.LoadAsync(folder.Path, token);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        saved = saved with
        {
            ChatAutoApprove = consent != 0,
            ChatAutoApproveAllOrdinary = consent == 1 ? true : null,
            ChatAutoApproveRevision = consent == 0 ? Guid.Empty : Guid.NewGuid()
        };
        var preferences = new WorkspacePreferences
        {
            AutoApprovalPolicy = consent == 3 ? ChatAutoApprovalPolicy.AllowAllOrdinary : ChatAutoApprovalPolicy.ExistingRules,
            AutoApprovalPolicyRevision = consent == 3 ? Guid.NewGuid() : Guid.Empty
        };
        var store = new WorkspaceStore(folder.Path, locks);
        var project = new WorkspaceProject(folder.Path, profile) { Sessions = [saved] };
        await store.UpdateAsync(state => state.Put(project) with { Preferences = preferences }, token);
        var access = await persistence.AcquireAsync(saved, token);
        Func<BackendProfile, IAgentBackend> create = factory.Create;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (create, configurationService, configuration));
        chat.ReadAutoApprovalPolicy = () => (preferences.AutoApprovalPolicy, preferences.AutoApprovalPolicyRevision);
        chat.VerifyAutoApproval = (expected, policy, admit, cancellation) => store.AuthorizeApprovalAsync(state =>
        {
            var current = state.Find(folder.Path)!.Sessions.Single();
            var durable = current.HasCurrentBroadAutoApproval(expected, state.Preferences, policy);
            return admit([], durable);
        }, chat.EnsureWritableAsync, cancellation);

        var broad = consent is 1 or 3;
        Assert.AreEqual(broad, chat.AutoApproveEnabled);
        var pendingCalls = new List<string>();
        try
        {
            Assert.IsTrue(chat.Start(new ChatSubmission("Synthetic replay only", profile, PermissionMode.Manual), token));
            while (chat.IsRunning)
            {
                if (chat.Approval is { Decision: null } approval)
                {
                    pendingCalls.Add(approval.Call.Name);
                    approval.Respond(new ApprovalDecision(false));
                }
                await Task.Delay(10, token);
            }

            Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
            switch (kind)
            {
                case BackendKind.Claude:
                    foreach (var id in new[] { "git", "terminal", "read", "write" })
                    {
                        var reply = ClaudeReply(wire, id);
                        Assert.AreEqual(broad ? "allow" : "deny", (string?)reply["behavior"], id);
                    }
                    Assert.AreEqual("deny", (string?)ClaudeReply(wire, "plan")["behavior"]);
                    CollectionAssert.AreEqual(broad ? new[] { "ExitPlanMode" } : new[] { "Bash", "Bash", "Read", "Write", "ExitPlanMode" }, pendingCalls);
                    break;
                case BackendKind.Codex:
                    foreach (var id in new[] { 10, 11 })
                        Assert.AreEqual(broad ? "accept" : "decline",
                            (string?)wire.Single(message => (int?)message["id"] == id && message.ContainsKey("result"))["result"]!["decision"]);
                    var grant = wire.Single(message => (int?)message["id"] == 12 && message.ContainsKey("result"))["result"]!;
                    Assert.AreEqual(0, grant["permissions"]!.AsObject().Count);
                    CollectionAssert.AreEqual(broad ? new[] { "RequestPermissions" } : new[] { "Bash", "ApplyPatch", "RequestPermissions" }, pendingCalls);
                    break;
                default:
                    Assert.AreEqual(3, handler.Bodies.Count);
                    var results = handler.Bodies.SelectMany(body => JsonNode.Parse(body)!["messages"]!.AsArray())
                        .Where(message => (string?)message?["role"] == "tool" && (string?)message?["tool_call_id"] == "read").ToArray();
                    Assert.IsTrue(results.Length > 0);
                    var result = (string?)results[0]!["content"] ?? string.Empty;
                    Assert.AreEqual(!broad, result.Contains("denied", StringComparison.OrdinalIgnoreCase));
                    CollectionAssert.AreEqual(broad ? new[] { "ask_user" } : new[] { "describe_session", "ask_user" }, pendingCalls);
                    break;
            }
            return true;
        }
        finally
        {
            chat.Approval?.Respond(new ApprovalDecision(false));
        }
    }

    private static JsonNode ClaudeReply(IEnumerable<JsonObject> wire, string id) =>
        wire.Single(message => (string?)message["type"] == "control_response" &&
            (string?)message["response"]?["request_id"] == id)["response"]!["response"]!;

    private static IReadOnlyList<string> Claude(JsonObject message)
    {
        var type = (string?)message["type"];
        if (type == "control_request")
        {
            var id = message["request_id"]!.ToJsonString();
            return [$$$$"""{"type":"control_response","response":{"subtype":"success","request_id":{{{{id}}}},"response":{}}}"""];
        }

        if (type == "user")
            return
            [
                """{"type":"system","subtype":"init","session_id":"11111111-1111-4111-8111-111111111111"}""",
                """{"type":"control_request","request_id":"git","request":{"subtype":"can_use_tool","tool_name":"Bash","tool_use_id":"git-tool","input":{"command":"git log --oneline -5","description":"Read recent history","timeout":10000}}}"""
            ];

        if (type != "control_response")
            return [];
        return (string?)message["response"]?["request_id"] switch
        {
            "git" => ["""{"type":"control_request","request_id":"terminal","request":{"subtype":"can_use_tool","tool_name":"Bash","tool_use_id":"terminal-tool","input":{"command":"pwd && ls","description":"Read working directory"}}}"""],
            "terminal" => ["""{"type":"control_request","request_id":"read","request":{"subtype":"can_use_tool","tool_name":"Read","tool_use_id":"read-tool","input":{"file_path":"fixture.txt"}}}"""],
            "read" => ["""{"type":"control_request","request_id":"write","request":{"subtype":"can_use_tool","tool_name":"Write","tool_use_id":"write-tool","input":{"file_path":"fixture.txt","content":"synthetic"}}}"""],
            "write" => ["""{"type":"control_request","request_id":"plan","request":{"subtype":"can_use_tool","tool_name":"ExitPlanMode","tool_use_id":"plan-tool","input":{"plan":"Synthetic plan"}}}"""],
            "plan" => ["""{"type":"result","subtype":"success","is_error":false,"session_id":"11111111-1111-4111-8111-111111111111"}"""],
            _ => []
        };
    }

    private static IReadOnlyList<string> Codex(JsonObject message)
    {
        var id = message["id"]?.ToJsonString();
        return (string?)message["method"] switch
        {
            "initialize" => [$$$$"""{"id":{{{{id}}}},"result":{}}"""],
            "account/read" => [$$$$"""{"id":{{{{id}}}},"result":{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}}"""],
            "thread/start" => [$$$$"""{"id":{{{{id}}}},"result":{"thread":{"id":"thread-replay"},"model":"replay"}}"""],
            "turn/start" =>
            [
                $$$$"""{"id":{{{{id}}}},"result":{"turn":{"id":"turn-replay","status":"inProgress"}}}""",
                """{"id":10,"method":"item/commandExecution/requestApproval","params":{"threadId":"thread-replay","turnId":"turn-replay","itemId":"command","command":"git log --oneline -5","availableDecisions":["accept","decline"]}}"""
            ],
            null when id == "10" => ["""{"id":11,"method":"item/fileChange/requestApproval","params":{"threadId":"thread-replay","turnId":"turn-replay","itemId":"patch","changes":[{"path":"fixture.txt","kind":{"type":"update"},"diff":"synthetic"}]}}"""],
            null when id == "11" => ["""{"id":12,"method":"item/permissions/requestApproval","params":{"threadId":"thread-replay","turnId":"turn-replay","itemId":"permission","permissions":{"network":{"enabled":true}}}}"""],
            null when id == "12" => ["""{"method":"turn/completed","params":{"threadId":"thread-replay","turn":{"id":"turn-replay","status":"completed"}}}"""],
            _ => []
        };
    }

    private sealed class ReplayHttp : HttpMessageHandler
    {
        internal List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var delta = Bodies.Count switch
            {
                1 => ToolChunk("read", "describe_session", "{}"),
                2 => ToolChunk("question", "ask_user", """{"question":"Synthetic user decision?"}"""),
                _ => """{"choices":[{"delta":{"content":"Done"}}]}"""
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"data: {delta}\n\ndata: [DONE]\n\n")
            };
        }

        private static string ToolChunk(string id, string name, string arguments) => JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = new { tool_calls = new[] { new { index = 0, id, function = new { name, arguments } } } } } }
        });
    }
}
