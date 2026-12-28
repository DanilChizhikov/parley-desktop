using System.Collections.Concurrent;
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

    [TestMethod]
    public async Task FactoryPreservesNativePlanAndDefaultInstructionsWithBlockingQuestions()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        using var http = new HttpClient(new FixtureHttp());
        var wire = new ConcurrentQueue<JsonObject>();
        var turns = 0;

        IReadOnlyList<string> Respond(JsonObject request)
        {
            wire.Enqueue(request);
            var id = request["id"]?.ToJsonString();
            var method = (string?)request["method"];
            return method switch
            {
                "initialize" => [$$$$"""{"id":{{{{id}}}},"result":{}}"""],
                "account/read" => [$$$$"""{"id":{{{{id}}}},"result":{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}}"""],
                "thread/start" or "thread/resume" => [$$$$"""{"id":{{{{id}}}},"result":{"thread":{"id":"thread-replay"},"model":"replay"}}"""],
                "turn/start" when Interlocked.Increment(ref turns) == 1 =>
                [
                    $$$$"""{"id":{{{{id}}}},"result":{"turn":{"id":"plan-replay","status":"inProgress"}}}""",
                    """{"id":"write","method":"item/fileChange/requestApproval","params":{"threadId":"thread-replay","turnId":"plan-replay","itemId":"write"}}"""
                ],
                "turn/start" =>
                [
                    $$$$"""{"id":{{{{id}}}},"result":{"turn":{"id":"default-replay","status":"inProgress"}}}""",
                    """{"method":"turn/completed","params":{"threadId":"thread-replay","turn":{"id":"default-replay","status":"completed"}}}"""
                ],
                null when id == "\"write\"" =>
                [
                    """{"id":"delegate","method":"item/tool/call","params":{"threadId":"thread-replay","turnId":"plan-replay","callId":"delegate","tool":"delegate_task","arguments":{"role":"worker","prompt":"Edit project"}}}"""
                ],
                null when id == "\"delegate\"" =>
                [
                    """{"id":"question","method":"item/tool/requestUserInput","params":{"threadId":"thread-replay","turnId":"plan-replay","itemId":"question","questions":[{"id":"color","header":"Color","question":"Choose a color","options":[{"label":"Blue","description":"Use blue"}]}]}}"""
                ],
                null when id == "\"question\"" =>
                [
                    """{"method":"item/completed","params":{"threadId":"thread-replay","turnId":"plan-replay","item":{"id":"proposed","type":"plan","text":"# Reviewed plan"}}}""",
                    """{"method":"turn/completed","params":{"threadId":"thread-replay","turn":{"id":"plan-replay","status":"completed"}}}"""
                ],
                _ => []
            };
        }

        await using var replay = new ReplayProcess(Respond);
        var factory = new BackendFactory(replay, http, null);
        var profile = new BackendProfile(BackendKind.Codex) { Executable = Environment.ProcessPath, Model = "replay" };
        var store = new ChatPersistence(temp.Path, new OperatingSystemSessionFileLocks());
        var saved = await store.CreateAsync(profile, token);
        await using var access = await store.AcquireAsync(saved, token);
        var transcript = new ChatTranscript();
        var approvals = new ConcurrentQueue<PendingApproval>();
        var question = new TaskCompletionSource<PendingApproval>(TaskCreationOptions.RunContinuationsAsynchronously);
        var plan = new TaskCompletionSource<PendingApproval>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ChatHost(message =>
        {
            transcript.Publish(message);
            return ValueTask.CompletedTask;
        }, (pending, added) =>
        {
            if (!added)
                return ValueTask.CompletedTask;
            approvals.Enqueue(pending);
            if (pending.Call.IsPlanReview)
                plan.TrySetResult(pending);
            else if (pending.Call.Name == "AskUserQuestion")
                question.TrySetResult(pending);
            else
                pending.Respond(new ApprovalDecision(false));
            return ValueTask.CompletedTask;
        });
        var backend = factory.Create(profile);
        await using var session = new AgentSession(backend, host, access.CreateBinding());
        var tools = new DesktopSessionTools();
        var registry = new ToolRegistry(tools);
        var policy = new SessionToolPolicy(access, registry, tools);
        var context = access.Metadata.CreateContext();
        var request = new TurnRequest("Plan first", context, PermissionMode.Plan) { ToolPolicy = policy };
        var running = session.RunTurnAsync(request, token);
        var pendingQuestion = await question.Task.WaitAsync(token);
        Assert.IsFalse(running.IsCompleted);
        Assert.IsFalse(plan.Task.IsCompleted);
        Assert.IsFalse(wire.Any(message => message["id"]?.ToJsonString() == "\"question\"" && message.ContainsKey("result")));
        var opened = wire.Single(message => (string?)message["method"] == "thread/start")["params"]!;
        var threadInstructions = opened["developerInstructions"]!.GetValue<string>();
        StringAssert.Contains(threadInstructions, "blocking request_user_input tool");
        StringAssert.Contains(threadInstructions, "Do not use request_user_input_async for decisions");
        var started = wire.Single(message => (string?)message["method"] == "turn/start")["params"]!;
        Assert.AreEqual("Plan first", started["input"]![0]!["text"]!.GetValue<string>());
        Assert.AreEqual("plan", started["collaborationMode"]!["mode"]!.GetValue<string>());
        var planSettings = started["collaborationMode"]!["settings"]!.AsObject();
        Assert.IsTrue(planSettings.ContainsKey("developer_instructions"));
        Assert.IsNull(planSettings["developer_instructions"]);
        Assert.AreEqual("never", started["approvalPolicy"]!.GetValue<string>());
        Assert.AreEqual("readOnly", started["sandboxPolicy"]!["type"]!.GetValue<string>());
        var denied = wire.Single(message => message["id"]?.ToJsonString() == "\"write\"");
        Assert.AreEqual("decline", denied["result"]!["decision"]!.GetValue<string>());
        var delegated = wire.Single(message => message["id"]?.ToJsonString() == "\"delegate\"");
        Assert.IsFalse(delegated["result"]!["success"]!.GetValue<bool>());
        Assert.IsFalse(opened["dynamicTools"]!.AsArray().Any(tool => (string?)tool?["name"] == DesktopSessionTools.DelegateTask));
        var questionDecision = new ApprovalDecision(true, """{"answers":{"color":["Blue"]}}""");
        pendingQuestion.Respond(questionDecision);
        var pendingPlan = await plan.Task.WaitAsync(token);
        Assert.IsFalse(running.IsCompleted);
        Assert.AreEqual(1, Volatile.Read(ref turns));
        Assert.AreEqual("ExitPlanMode", pendingPlan.Call.Name);
        StringAssert.Contains(pendingPlan.Call.ArgumentsJson, "# Reviewed plan");
        var reply = wire.Single(message => message["id"]?.ToJsonString() == "\"question\"");
        Assert.AreEqual("Blue", reply["result"]!["answers"]!["color"]!["answers"]![0]!.GetValue<string>());
        var approve = new ApprovalDecision(true);
        pendingPlan.Respond(approve, PermissionMode.AcceptEdits);
        Assert.AreEqual(TurnStatus.Completed, (await running.WaitAsync(token)).Status);
        Assert.HasCount(2, approvals);
        var followUp = new PlanFollowUp();
        followUp.Record(pendingPlan.Call, pendingPlan.Decision!);
        var continuation = followUp.Next(BackendKind.Codex, PermissionMode.Plan)!.Value;
        Assert.AreEqual("Implement the plan.", continuation.Prompt);
        Assert.AreEqual(PermissionMode.AcceptEdits, continuation.Mode);
        var nextContext = context with { BackendSessionId = transcript.BackendSessionId };
        var next = new TurnRequest(continuation.Prompt, nextContext, continuation.Mode) { ToolPolicy = policy };
        Assert.AreEqual(TurnStatus.Completed, (await session.RunTurnAsync(next, token)).Status);
        var resumed = wire.Single(message => (string?)message["method"] == "thread/resume")["params"]!;
        Assert.AreEqual(threadInstructions, resumed["developerInstructions"]!.GetValue<string>());
        Assert.AreEqual("thread-replay", resumed["threadId"]!.GetValue<string>());
        var continued = wire.Last(message => (string?)message["method"] == "turn/start")["params"]!;
        Assert.AreEqual("default", continued["collaborationMode"]!["mode"]!.GetValue<string>());
        var defaultSettings = continued["collaborationMode"]!["settings"]!.AsObject();
        Assert.IsTrue(defaultSettings.ContainsKey("developer_instructions"));
        Assert.IsNull(defaultSettings["developer_instructions"]);
        Assert.AreEqual("workspaceWrite", continued["sandboxPolicy"]!["type"]!.GetValue<string>());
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
