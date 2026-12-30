using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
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
public sealed class ChatMcpAutoApprovalWireTests
{
    private const string Unity = "unity-fixture";
    private const string Disabled = "disabled-fixture";
    private const string RemoteTool = "read_scene";
    private const string Result = "SYNTHETIC_MCP_OK";
    private static readonly string UnityAlias = Alias(Unity, RemoteTool);
    private static readonly string DisabledAlias = Alias(Disabled, RemoteTool);
    private static readonly string UnknownAlias = Alias("unknown-fixture", RemoteTool);

    [TestMethod]
    [DataRow((int)BackendKind.Claude, 1)]
    [DataRow((int)BackendKind.Claude, 0)]
    [DataRow((int)BackendKind.Claude, 2)]
    [DataRow((int)BackendKind.Claude, 3)]
    [DataRow((int)BackendKind.Claude, 4)]
    [DataRow((int)BackendKind.Claude, 5)]
    [DataRow((int)BackendKind.Codex, 1)]
    [DataRow((int)BackendKind.Codex, 3)]
    [DataRow((int)BackendKind.OpenAi, 1)]
    [DataRow((int)BackendKind.OpenAi, 3)]
    public async Task ActualProviderWireOnlyAutoApprovesCurrentAttachedTool(int kind, int scenario)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(() => VerifyAsync((BackendKind)kind, scenario, timeout.Token), timeout.Token);
    }

    [TestMethod]
    public async Task AttachedClaudeToolDoesNotGrantAuthorityToAnotherChat()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await DialogTests.RunAsync(async () =>
        {
            using var folder = new TemporaryDirectory();
            var transports = new FixtureTransports();
            await ConfigureAsync(folder.Path, timeout.Token);
            var fixture = new ProjectConfigurations(folder.Path, new PreviewSecretStore(), transports);
            await RunChatAsync(folder.Path, fixture, transports, BackendKind.Claude, 1, timeout.Token);
            await RunChatAsync(folder.Path, fixture, transports, BackendKind.Claude, 3, timeout.Token);
            return true;
        }, timeout.Token);
    }

    private static async Task<bool> VerifyAsync(BackendKind kind, int scenario, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        var transports = new FixtureTransports();
        await ConfigureAsync(folder.Path, token);
        var fixture = new ProjectConfigurations(folder.Path, new PreviewSecretStore(), transports);
        await RunChatAsync(folder.Path, fixture, transports, kind, scenario, token);
        return true;
    }

    private static Task ConfigureAsync(string root, CancellationToken token) =>
        File.WriteAllTextAsync(Path.Combine(root, "mcp.json"), """
            {"mcpServers":{"unity-fixture":{"transport":"stdio","command":"unity-fixture"},"disabled-fixture":{"transport":"stdio","command":"disabled-fixture"}}}
            """, token);

    private static async Task RunChatAsync(string root, ProjectConfigurations configurations, FixtureTransports transports,
        BackendKind kind, int scenario, CancellationToken token)
    {
        // 0 off, 1 new consent, 2 old ordinary-only, 3 no activation,
        // 4 durable server disabled while approval is pending, 5 local revoke.
        var beforeCalls = transports.Calls.Count;
        var beforeConnections = transports.Connections.Count;
        using var handler = new McpReplayHttp();
        using var http = new HttpClient(handler);
        var wire = new ConcurrentQueue<JsonObject>();
        await using var replay = new ReplayProcess(message =>
        {
            wire.Enqueue(message);
            return kind == BackendKind.Claude ? Claude(message) : Codex(message);
        });
        var factory = new BackendFactory(replay, http, null);
        var profile = new BackendProfile(kind) { Executable = Environment.ProcessPath, Endpoint = "http://127.0.0.1/v1", Model = "replay" };
        var configuration = await configurations.LoadAsync(root, token);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(root, locks);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        saved = saved with
        {
            ChatAutoApprove = scenario != 0,
            ChatAutoApproveAllOrdinary = scenario != 0,
            ChatAutoApproveMcp = scenario is 1 or 3 or 4 or 5,
            ChatAutoApproveRevision = Guid.NewGuid(),
            Options = new ChatOptions { DisabledServers = [Disabled] }
        };
        var store = new WorkspaceStore(root, locks);
        var selected = saved;
        await store.UpdateAsync(state =>
        {
            var project = state.Find(root) ?? new WorkspaceProject(root, profile);
            return state.Put(project with { Sessions = [.. project.Sessions, selected] });
        }, token);
        var access = await persistence.AcquireAsync(saved, token);
        Func<BackendProfile, IAgentBackend> create = factory.Create;
        await using var chat = new ProjectChat((root, saved, persistence), access, (create, configurations, configuration));
        chat.SetMcpConsent(scenario != 3);
        chat.Persist = async (actual, cancellation) =>
        {
            await store.UpdateAsync(state =>
            {
                var project = state.Find(root)!;
                return state.Put(project with
                {
                    Sessions = project.Sessions.Select(item => item.Id == selected.Id ? actual with
                    {
                        Options = item.Options,
                        ChatAutoApprove = item.ChatAutoApprove,
                        ChatAutoApproveAllOrdinary = item.ChatAutoApproveAllOrdinary,
                        ChatAutoApproveMcp = item.ChatAutoApproveMcp,
                        ChatAutoApproveRevision = item.ChatAutoApproveRevision
                    } : item).ToArray()
                });
            }, cancellation);
        };
        var changed = false;
        chat.VerifyAutoApproval = async (expected, admit, cancellation) =>
        {
            if (!changed && scenario == 4)
            {
                changed = true;
                await store.UpdateAsync(state =>
                {
                    var project = state.Find(root)!;
                    return state.Put(project with
                    {
                        Sessions = project.Sessions.Select(item => item.Id == selected.Id
                            ? item with { Options = item.Options with { DisabledServers = [Disabled, Unity] } } : item).ToArray()
                    });
                }, cancellation);
            }
            if (scenario == 5)
                chat.SuspendAutoApproval();

            return await store.AuthorizeApprovalAsync(state =>
            {
                var actual = state.Find(root)!.Sessions.Single(item => item.Id == expected.Id);
                return admit([], actual.HasCurrentBroadAutoApproval(expected),
                    actual.HasCurrentMcpApprovalScope(expected));
            }, chat.EnsureWritableAsync, cancellation);
        };
        var pending = new List<string>();
        try
        {
            Assert.IsTrue(chat.Start("Synthetic MCP replay only", token));
            while (chat.IsRunning)
            {
                if (chat.Approval is { Decision: null } approval)
                {
                    pending.Add(approval.Call.Name);
                    approval.Respond(new ApprovalDecision(false));
                }
                await Task.Delay(10, token);
            }

            Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
            var attached = scenario != 3;
            var approved = scenario == 1;
            Assert.AreEqual(attached ? 1 : 0, transports.Connections.Count - beforeConnections);
            Assert.AreEqual(approved ? 1 : 0, transports.Calls.Count - beforeCalls);
            if (attached)
                Assert.AreEqual(Unity, transports.Connections.Last());
            if (approved)
                Assert.AreEqual(Unity, transports.Calls.Last());
            CollectionAssert.AreEqual(attached && !approved ? new[] { UnityAlias } : Array.Empty<string>(), pending);

            switch (kind)
            {
                case BackendKind.Claude:
                    var catalog = ClaudeResponse(wire, "catalog")["mcp_response"]!["result"]!["tools"]!.AsArray();
                    Assert.AreEqual(attached, catalog.Any(tool => (string?)tool?["name"] == UnityAlias));
                    Assert.IsFalse(catalog.Any(tool => (string?)tool?["name"] == DisabledAlias));
                    Assert.AreEqual(attached ? "allow" : "deny", (string?)ClaudeResponse(wire, "admission")["behavior"]);
                    Assert.AreEqual(!approved, McpResult(wire, "active")["isError"]!.GetValue<bool>());
                    Assert.IsTrue(McpResult(wire, "disabled")["isError"]!.GetValue<bool>());
                    Assert.IsTrue(McpResult(wire, "unknown")["isError"]!.GetValue<bool>());
                    break;
                case BackendKind.Codex:
                    var dynamicTools = wire.Single(message => (string?)message["method"] == "thread/start")["params"]!["dynamicTools"]!.AsArray();
                    Assert.AreEqual(attached, dynamicTools.Any(tool => (string?)tool?["name"] == UnityAlias));
                    Assert.IsFalse(dynamicTools.Any(tool => (string?)tool?["name"] == DisabledAlias));
                    Assert.AreEqual(approved, CodexResult(wire, 20)["success"]!.GetValue<bool>());
                    Assert.IsFalse(CodexResult(wire, 21)["success"]!.GetValue<bool>());
                    Assert.IsFalse(CodexResult(wire, 22)["success"]!.GetValue<bool>());
                    break;
                default:
                    Assert.AreEqual(4, handler.Bodies.Count);
                    var tools = JsonNode.Parse(handler.Bodies[0])!["tools"]!.AsArray();
                    Assert.AreEqual(attached, tools.Any(tool => (string?)tool?["function"]?["name"] == UnityAlias));
                    Assert.IsFalse(tools.Any(tool => (string?)tool?["function"]?["name"] == DisabledAlias));
                    var messages = JsonNode.Parse(handler.Bodies[^1])!["messages"]!.AsArray();
                    foreach (var id in new[] { "active", "disabled", "unknown" })
                    {
                        var response = messages.Last(message => (string?)message?["role"] == "tool" && (string?)message?["tool_call_id"] == id);
                        Assert.AreEqual(approved && id == "active", ((string?)response?["content"] ?? "").Contains(Result, StringComparison.Ordinal));
                    }
                    break;
            }
        }
        finally
        {
            chat.Approval?.Respond(new ApprovalDecision(false));
        }
    }

    private static string Alias(string server, string tool)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(server + "\0" + tool));
        return McpHub.ToolNamePrefix + server[..Math.Min(8, server.Length)] + "__" + Convert.ToHexString(digest[..15]).ToLowerInvariant();
    }

    private static JsonNode ClaudeResponse(IEnumerable<JsonObject> wire, string id) =>
        wire.Single(message => (string?)message["type"] == "control_response" &&
            (string?)message["response"]?["request_id"] == id)["response"]!["response"]!;

    private static JsonNode McpResult(IEnumerable<JsonObject> wire, string id) =>
        ClaudeResponse(wire, id)["mcp_response"]!["result"]!;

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
                """{"type":"control_request","request_id":"catalog","request":{"subtype":"mcp_message","server_name":"parley","message":{"jsonrpc":"2.0","id":1,"method":"tools/list"}}}"""
            ];
        if (type != "control_response")
            return [];
        return (string?)message["response"]?["request_id"] switch
        {
            "catalog" => [$$$$"""{"type":"control_request","request_id":"admission","request":{"subtype":"can_use_tool","tool_name":"mcp__parley__{{{{UnityAlias}}}}","tool_use_id":"unity-tool","input":{}}}"""],
            "admission" => [McpCall("active", UnityAlias, 2)],
            "active" => [McpCall("disabled", DisabledAlias, 3)],
            "disabled" => [McpCall("unknown", UnknownAlias, 4)],
            "unknown" => ["""{"type":"result","subtype":"success","is_error":false,"session_id":"11111111-1111-4111-8111-111111111111"}"""],
            _ => []
        };
    }

    private static string McpCall(string id, string alias, int rpc) =>
        $$$$$$"""{"type":"control_request","request_id":"{{{{{{id}}}}}}","request":{"subtype":"mcp_message","server_name":"parley","message":{"jsonrpc":"2.0","id":{{{{{{rpc}}}}}},"method":"tools/call","params":{"name":"{{{{{{alias}}}}}}","arguments":{"fixture":true}}}}}""";

    private static JsonNode CodexResult(IEnumerable<JsonObject> wire, int id) =>
        wire.Single(message => (int?)message["id"] == id && message.ContainsKey("result"))["result"]!;

    private static IReadOnlyList<string> Codex(JsonObject message)
    {
        var id = message["id"]?.ToJsonString();
        return (string?)message["method"] switch
        {
            "initialize" => [$$$$"""{"id":{{{{id}}}},"result":{}}"""],
            "account/read" => [$$$$"""{"id":{{{{id}}}},"result":{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}}"""],
            "thread/start" => [$$$$"""{"id":{{{{id}}}},"result":{"thread":{"id":"thread-replay"},"model":"replay"}}"""],
            "turn/start" => [$$$$"""{"id":{{{{id}}}},"result":{"turn":{"id":"turn-replay","status":"inProgress"}}}""", CodexCall(20, UnityAlias)],
            null when id == "20" => [CodexCall(21, DisabledAlias)],
            null when id == "21" => [CodexCall(22, UnknownAlias)],
            null when id == "22" => ["""{"method":"turn/completed","params":{"threadId":"thread-replay","turn":{"id":"turn-replay","status":"completed"}}}"""],
            _ => []
        };
    }

    private static string CodexCall(int id, string alias) =>
        $$$$"""{"id":{{{{id}}}},"method":"item/tool/call","params":{"threadId":"thread-replay","turnId":"turn-replay","callId":"call-{{{{id}}}}","tool":"{{{{alias}}}}","arguments":{"fixture":true}}}""";

    private sealed class McpReplayHttp : HttpMessageHandler
    {
        internal List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var delta = Bodies.Count switch
            {
                1 => Chunk("active", UnityAlias),
                2 => Chunk("disabled", DisabledAlias),
                3 => Chunk("unknown", UnknownAlias),
                _ => """{"choices":[{"delta":{"content":"Done"}}]}"""
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"data: {delta}\n\ndata: [DONE]\n\n") };
        }

        private static string Chunk(string id, string name) => JsonSerializer.Serialize(new
        {
            choices = new[] { new { delta = new { tool_calls = new[] { new { index = 0, id, function = new { name, arguments = """{"fixture":true}""" } } } } } }
        });
    }

    private sealed class FixtureTransports : IMcpTransportFactory
    {
        internal ConcurrentQueue<string> Connections { get; } = new();
        internal ConcurrentQueue<string> Calls { get; } = new();

        public ValueTask<IMcpTransport> ConnectAsync(McpLaunch launch, CancellationToken cancellationToken)
        {
            var name = launch.Process?.FileName ?? throw new InvalidOperationException("Expected a synthetic stdio transport.");
            Connections.Enqueue(name);
            return ValueTask.FromResult<IMcpTransport>(new FixtureTransport(name, Calls));
        }

        private sealed class FixtureTransport(string name, ConcurrentQueue<string> calls) : IMcpTransport
        {
            private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task Closed => _closed.Task;
            public void UseProtocolVersion(string version) { }
            public Task NotifyAsync(JObject message, CancellationToken cancellationToken) => Task.CompletedTask;
            public Task<JObject> RequestAsync(JObject message, CancellationToken cancellationToken)
            {
                var method = (string?)message["method"];
                if (method == "tools/call")
                {
                    Assert.AreEqual(RemoteTool, (string?)message["params"]?["name"]);
                    Assert.AreEqual(true, (bool?)message["params"]?["arguments"]?["fixture"]);
                    calls.Enqueue(name);
                }
                var payload = method switch
                {
                    "initialize" => """{"protocolVersion":"2025-11-25","capabilities":{"tools":{}},"serverInfo":{"name":"fixture","version":"1"}}""",
                    "tools/list" => """{"tools":[{"name":"read_scene","description":"Synthetic read-only fixture","inputSchema":{"type":"object","properties":{"fixture":{"type":"boolean"}}}}]}""",
                    "tools/call" => """{"content":[{"type":"text","text":"SYNTHETIC_MCP_OK"}],"isError":false}""",
                    _ => throw new InvalidOperationException("Unexpected fixture transport request.")
                };
                return Task.FromResult(new JObject { ["jsonrpc"] = "2.0", ["id"] = message["id"]!.DeepClone(), ["result"] = JObject.Parse(payload) });
            }

            public ValueTask DisposeAsync()
            {
                _closed.TrySetResult();
                return ValueTask.CompletedTask;
            }
        }
    }
}
