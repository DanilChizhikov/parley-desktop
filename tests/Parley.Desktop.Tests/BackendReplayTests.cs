using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class BackendReplayTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public async Task FactoryBackendsStreamThroughAPersistentCoreSession(int backendKind)
    {
        var kind = (BackendKind)backendKind;
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var http = new HttpClient(new FixtureHttp());
        Func<JsonObject, IReadOnlyList<string>> script = kind == BackendKind.Claude ? Claude : Codex;
        await using var replay = new ReplayProcess(script);
        var factory = new BackendFactory(replay, http, null);
        var profile = new BackendProfile(kind)
        {
            Executable = Environment.ProcessPath,
            Endpoint = "http://127.0.0.1/v1",
            Model = "replay"
        };
        var store = new ChatPersistence(temp.Path, new OperatingSystemSessionFileLocks());
        var saved = await store.CreateAsync(profile, deadline.Token);
        await using var access = await store.AcquireAsync(saved, deadline.Token);
        var transcript = new ChatTranscript();
        var approvals = new List<PendingApproval>();
        var host = new ChatHost(message =>
        {
            transcript.Publish(message);
            return ValueTask.CompletedTask;
        }, (approval, added) =>
        {
            if (added)
            {
                approvals.Add(approval);
                approval.Respond(new ApprovalDecision(false));
            }

            return ValueTask.CompletedTask;
        });
        var backend = factory.Create(profile);
        await using var session = new AgentSession(backend, host, access.CreateBinding());
        var tools = new DesktopSessionTools();
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(access, registry, tools);
        var request = new TurnRequest("hello", access.Metadata.CreateContext()) { ToolPolicy = policy };

        var result = await session.RunTurnAsync(request, deadline.Token);

        Assert.AreEqual(TurnStatus.Completed, result.Status, result.ErrorCode);
        Assert.AreEqual("Hello from replay", transcript.Lines.Single().Content.ToString());
        if (kind == BackendKind.Codex)
        {
            Assert.AreEqual("thread-replay", transcript.BackendSessionId);
            Assert.HasCount(1, approvals);
        }
    }

    private static IReadOnlyList<string> Claude(JsonObject request)
    {
        var type = (string?)request["type"];
        if (type == "control_request")
        {
            var id = request["request_id"]!.ToJsonString();
            return [$$$$"""{"type":"control_response","response":{"subtype":"success","request_id":{{{{id}}}},"response":{}}}"""];
        }

        return type == "user"
            ?
            [
                """{"type":"system","subtype":"init","session_id":"11111111-1111-4111-8111-111111111111"}""",
                """{"type":"stream_event","event":{"type":"message_start","message":{"id":"m1","model":"replay"}}}""",
                """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hello from replay"}}}""",
                """{"type":"result","subtype":"success","is_error":false,"session_id":"11111111-1111-4111-8111-111111111111"}"""
            ]
            : [];
    }

    private static IReadOnlyList<string> Codex(JsonObject request)
    {
        var id = request["id"]?.ToJsonString();
        var method = (string?)request["method"];
        return method switch
        {
            "initialize" => [$$$$"""{"id":{{{{id}}}},"result":{}}"""],
            "account/read" => [$$$$"""{"id":{{{{id}}}},"result":{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}}"""],
            "thread/start" => [$$$$"""{"id":{{{{id}}}},"result":{"thread":{"id":"thread-replay"},"model":"replay"}}"""],
            "turn/start" =>
            [
                $$$$"""{"id":{{{{id}}}},"result":{"turn":{"id":"turn-replay","status":"inProgress"}}}""",
                """{"method":"item/agentMessage/delta","params":{"threadId":"thread-replay","turnId":"turn-replay","itemId":"text","delta":"Hello from replay"}}""",
                """{"id":10,"method":"item/commandExecution/requestApproval","params":{"threadId":"thread-replay","turnId":"turn-replay","itemId":"command","command":"pwd"}}"""
            ],
            null when id == "10" && (string?)request["result"]?["decision"] == "decline" =>
            [
                """{"method":"turn/completed","params":{"threadId":"thread-replay","turn":{"id":"turn-replay","status":"completed"}}}"""
            ],
            _ => []
        };
    }

    private sealed class FixtureHttp : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var delta = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = "Hello from replay" } } } });
            var content = new StringContent($"data: {delta}\n\ndata: [DONE]\n\n");
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            return Task.FromResult(response);
        }
    }
}
