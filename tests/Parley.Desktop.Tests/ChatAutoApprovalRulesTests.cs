using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatAutoApprovalRulesTests
{
    [TestMethod]
    public void OrdinaryCardsShareAllowOnceWithoutRigidOptionalProviderSchemas()
    {
        Assert.IsTrue(Allowed(new ToolCall("one", "Bash", """{"command":"git log --oneline -5","timeout":10.5,"description":"History"}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("two", "Read", """{"file_path":"fixture","allow_large":true}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("three", "NotebookEdit", """{"notebook_path":"fixture.ipynb","new_source":"fixture","edit_mode":"replace"}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("four", "Edit", """{"file_path":"/fixture/file","old_string":"a","new_string":"","providerMetadata":{"version":2}}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("five", "FutureNativeTool", """{"input":"fixture"}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("six", "Bash", """{"itemId":"cmd","command":"fixture command","startedAtMs":123,"networkApprovalContext":null,"commandActions":[],"availableDecisions":["accept",{"acceptWithExecpolicyAmendment":{}},"decline"]}"""), BackendKind.Codex));
        Assert.IsTrue(Allowed(new ToolCall("stdin", "Bash", """{"itemId":"stdin","kind":"writeStdin","command":null,"startedAtMs":125}"""), BackendKind.Codex));
        Assert.IsTrue(Allowed(new ToolCall("command-no-preview", "Bash", """{"itemId":"cmd","kind":"command","command":null,"startedAtMs":126}"""), BackendKind.Codex));
        Assert.IsTrue(Allowed(new ToolCall("seven", "ApplyPatch", """{"itemId":"change","startedAtMs":124,"grantRoot":null,"changes":[{"path":"file","kind":{"type":"update"},"diff":"fixture"}]}"""), BackendKind.Codex));
        Assert.IsTrue(ChatAutoApprovalRules.Allows(new ToolCall("eight", "describe_session", "{}"), BackendKind.OpenAi, registeredRead: true));
        Assert.IsFalse(Allowed(new ToolCall("eight", "describe_session", "{}"), BackendKind.OpenAi));
        Assert.IsFalse(Allowed(new ToolCall("nine", "Bash", """{"command":"fixture"}"""), BackendKind.OpenAi));
    }

    [TestMethod]
    public void SpecialCardsAndUnknownMcpAliasesRemainManual()
    {
        foreach (var name in new[] { "RequestPermissions", "AskUserQuestion", "EnterPlanMode", "ExitPlanMode", "delegate_task",
                     "submit_lead_plan", "ask_user", "Agent", "EnterWorktree", "ExitWorktree", "unity_play", "unity_stop" })
        {
            var call = new ToolCall("protected", name, "{}");
            Assert.AreNotEqual(RequestCardKind.Permission, RequestCards.Classify(call), name);
            Assert.IsFalse(Allowed(call, BackendKind.Claude), name);
        }

        var human = new ToolCall("human", "Bash", """{"itemId":"checkpoint","kind":"humanCommand","command":"fixture"}""");
        Assert.AreEqual(RequestCardKind.ProtectedPermission, RequestCards.Classify(human));
        Assert.IsFalse(Allowed(human, BackendKind.Codex));
        Assert.IsFalse(Allowed(new ToolCall("future-kind", "Bash", """{"itemId":"checkpoint","kind":"future","command":"fixture"}"""), BackendKind.Codex));
        Assert.IsFalse(Allowed(new ToolCall("protected", "unknown", "{}"), BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("protected", "malformed tool", "{}"), BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("protected", "mcp__server__read", "{}"), BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("protected", "parley_mcp_fixture__unknown", "{}"), BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("6", "Bash", """{"command":"fixture"}""") { IsPlanReview = true }, BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("7", "Bash", """{"command":"fixture"}""") { IsDeferredQuestion = true }, BackendKind.Claude));
        Assert.IsTrue(ChatAutoApprovalRules.Allows(new ToolCall("mcp", "parley_mcp_fixture__registered", """{"questions":["remote tool argument"]}"""),
            BackendKind.Claude, registeredRead: false, registeredMcp: true));
    }

    [TestMethod]
    public void MalformedOrPermissionExpandingRequestsAreNeverClassifiedAsOrdinary()
    {
        foreach (var arguments in new[]
        {
            """{"command":"fixture","dangerouslyDisableSandbox":true}""",
            """{"command":"fixture","wantsUnfiltered":true}""",
            """{"command":"fixture","wantsLocalPorts":true}""",
            """{"command":"fixture","command":"replacement"}""",
            """{"command":42}""",
            """{"command":""}""",
            "{",
            "[]"
        })
            Assert.IsFalse(Allowed(new ToolCall("fixture", "Bash", arguments), BackendKind.Claude), arguments);

        foreach (var arguments in new[]
        {
            """{"itemId":"cmd","command":"fixture","availableDecisions":["decline"]}""",
            """{"itemId":"cmd","command":"fixture","grantRoot":"/fixture"}""",
            """{"itemId":"cmd","command":"fixture","networkApprovalContext":{}}""",
            """{"itemId":"cmd","command":"fixture","permissions":{}}""",
            """{"itemId":"cmd","kind":42,"command":"fixture"}""",
            """{"itemId":"cmd","kind":"writeStdin","command":42}""",
        })
            Assert.IsFalse(Allowed(new ToolCall("fixture", "Bash", arguments), BackendKind.Codex), arguments);
        Assert.IsFalse(Allowed(new ToolCall("fixture", "ApplyPatch", """{"itemId":"patch","grantRoot":"/fixture","changes":[{}]}"""), BackendKind.Codex));
        Assert.IsFalse(Allowed(new ToolCall("fixture", "ApplyPatch", """{"itemId":"patch","changes":[42]}"""), BackendKind.Codex));
    }

    private static bool Allowed(ToolCall call, BackendKind provider) =>
        ChatAutoApprovalRules.Allows(call, provider, registeredRead: false);
}
