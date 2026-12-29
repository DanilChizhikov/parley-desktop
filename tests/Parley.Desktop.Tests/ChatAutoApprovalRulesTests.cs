using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatAutoApprovalRulesTests
{
    [TestMethod]
    public void BroadPolicyMustBeDeliberatelySelectedAndCannotOverrideRequiredModes()
    {
        var call = new ToolCall("fixture", "Bash", """{"command":"arbitrary fixture command"}""");
        Assert.IsFalse(Allowed(call, BackendKind.Claude, PermissionMode.Manual, ChatAutoApprovalPolicy.ExistingRules));
        Assert.IsTrue(Allowed(call, BackendKind.Claude));
        Assert.IsTrue(Allowed(call, BackendKind.Claude, PermissionMode.AcceptEdits));
        foreach (var mode in new[] { PermissionMode.Plan, PermissionMode.DontAsk, PermissionMode.BypassPermissions, PermissionMode.Auto })
            Assert.IsFalse(Allowed(call, BackendKind.Claude, mode));

        Assert.IsTrue(ChatAutoApprovalRules.Allows(call, BackendKind.Claude, PermissionMode.Manual,
            ChatAutoApprovalPolicy.ExistingRules, [new ToolAllowRule("Bash", "arbitrary fixture")], "/fixture", false));
        Assert.IsFalse(ChatAutoApprovalRules.Allows(call, BackendKind.Claude, PermissionMode.Manual,
            ChatAutoApprovalPolicy.ExistingRules, [new ToolAllowRule("Bash", "different")], "/fixture", false));
    }

    [TestMethod]
    public void ExactProviderOrdinaryTypesAreEligibleButProtectedOrUnknownStayManual()
    {
        Assert.IsTrue(Allowed(new ToolCall("1", "Edit", """{"file_path":"/fixture/file","old_string":"a","new_string":""}"""), BackendKind.Claude));
        Assert.IsTrue(Allowed(new ToolCall("2", "Bash", """{"itemId":"cmd","command":"fixture command","availableDecisions":["accept","decline"]}"""), BackendKind.Codex));
        Assert.IsTrue(Allowed(new ToolCall("3", "ApplyPatch", """{"itemId":"change","changes":[{"path":"file","kind":{"type":"update"},"diff":"fixture"}]}"""), BackendKind.Codex));
        Assert.IsTrue(ChatAutoApprovalRules.Allows(new ToolCall("4", "describe_session", "{}"), BackendKind.OpenAi,
            PermissionMode.Manual, ChatAutoApprovalPolicy.AllowAllOrdinary, [], "/fixture", registeredRead: true));
        Assert.IsFalse(Allowed(new ToolCall("4", "describe_session", "{}"), BackendKind.OpenAi));
        Assert.IsFalse(Allowed(new ToolCall("5", "Bash", """{"command":"fixture"}"""), BackendKind.OpenAi));

        foreach (var name in new[] { "RequestPermissions", "AskUserQuestion", "EnterPlanMode", "ExitPlanMode", "delegate_task",
                     "submit_lead_plan", "ask_user", "mcp__server__read", "unknown", "unity_profile_capture" })
            Assert.IsFalse(Allowed(new ToolCall("protected", name, "{}"), BackendKind.Claude), name);
        Assert.IsFalse(Allowed(new ToolCall("6", "Bash", """{"command":"fixture"}""") { IsPlanReview = true }, BackendKind.Claude));
        Assert.IsFalse(Allowed(new ToolCall("7", "Bash", """{"command":"fixture"}""") { IsDeferredQuestion = true }, BackendKind.Claude));
    }

    [TestMethod]
    public void MalformedOrPermissionExpandingRequestsAreNeverClassifiedAsOrdinary()
    {
        foreach (var arguments in new[]
        {
            """{"command":"fixture","dangerouslyDisableSandbox":true}""",
            """{"command":"fixture","command":"replacement"}""",
            """{"command":"fixture","timeout":"invalid"}""",
            """{"command":"fixture","unknownSecurityField":true}""",
            """{"command":42}""",
            """{"command":""}""",
            """{"command":"fixture","questions":[]}""",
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
        })
            Assert.IsFalse(Allowed(new ToolCall("fixture", "Bash", arguments), BackendKind.Codex), arguments);
        Assert.IsFalse(Allowed(new ToolCall("fixture", "ApplyPatch", """{"itemId":"patch","grantRoot":"/fixture","changes":[{}]}"""), BackendKind.Codex));
        Assert.IsFalse(Allowed(new ToolCall("fixture", "ApplyPatch", """{"itemId":"patch","changes":[42]}"""), BackendKind.Codex));
    }

    private static bool Allowed(ToolCall call, BackendKind provider, PermissionMode mode = PermissionMode.Manual,
        ChatAutoApprovalPolicy policy = ChatAutoApprovalPolicy.AllowAllOrdinary) =>
        ChatAutoApprovalRules.Allows(call, provider, mode, policy, [], "/fixture", false);
}
