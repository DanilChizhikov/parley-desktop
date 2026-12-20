using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class PlanFollowUpTests
{
    [TestMethod]
    [DataRow((int)PermissionMode.Manual)]
    [DataRow((int)PermissionMode.AcceptEdits)]
    [DataRow((int)PermissionMode.BypassPermissions)]
    public void BothProvidersHonorTheApprovedModeAndCancellation(int value)
    {
        var mode = (PermissionMode)value;
        var call = new ToolCall("plan", "ExitPlanMode", "{}") { IsPlanReview = true };
        var approved = new ApprovalDecision(true) { ApprovedMode = mode };
        var cancelled = new ApprovalDecision(false);
        var review = new PlanFollowUp();
        review.Record(call, approved);
        Assert.AreEqual(mode, review.Next(BackendKind.Codex, PermissionMode.Plan)?.Mode);
        Assert.IsNull(review.Next(BackendKind.Claude, PermissionMode.Plan));
        review.RequestRestart();
        Assert.AreEqual(mode, review.Next(BackendKind.Claude, PermissionMode.Plan)?.Mode);
        review.Record(call, cancelled);
        Assert.IsNull(review.Next(BackendKind.Codex, PermissionMode.Plan));
        Assert.IsNull(review.Next(BackendKind.Claude, PermissionMode.Plan));
        Assert.IsNull(review.Next(BackendKind.OpenAi, PermissionMode.Plan));
    }

    [TestMethod]
    [DataRow((int)BackendKind.Codex, false, true)]
    [DataRow((int)BackendKind.Claude, true, true)]
    [DataRow((int)BackendKind.Claude, false, false)]
    public void ApprovingStartsExactlyOneImplementation(int provider, bool restartRequested, bool expected)
    {
        var review = new PlanFollowUp();
        var call = new ToolCall("a", "ExitPlanMode", "{}") { IsPlanReview = true };
        var decision = new ApprovalDecision(true) { ApprovedMode = PermissionMode.AcceptEdits };
        review.Record(call, decision);
        var kind = (BackendKind)provider;
        if (restartRequested)
        {
            review.RequestRestart();
        }

        var next = review.Next(kind, PermissionMode.Plan);
        Assert.AreEqual(expected, next.HasValue);
        if (expected)
        {
            Assert.AreEqual("Implement the plan.", next!.Value.Prompt);
            Assert.AreEqual(PermissionMode.AcceptEdits, next.Value.Mode);
        }
    }

    [TestMethod]
    public void FeedbackAndDeferredQuestionsReturnToPlanning()
    {
        var review = new PlanFollowUp();
        var plan = new ToolCall("a", "ExitPlanMode", "{}") { IsPlanReview = true };
        var feedback = new ApprovalDecision(false, Message: "Include tests");
        review.Record(plan, feedback);
        Assert.AreEqual("Include tests", review.Next(BackendKind.Codex, PermissionMode.Plan)?.Prompt);
        Assert.IsNull(review.Next(BackendKind.Claude, PermissionMode.Plan));
        var question = new ToolCall("q", "AskUserQuestion", """{"questions":[{"id":"q","question":"Color?"}]}""") { IsDeferredQuestion = true };
        var answer = new ApprovalDecision(true, """{"answers":{"q":"Blue"}}""");
        review.Record(question, answer);
        var next = review.Next(BackendKind.Codex, PermissionMode.Plan);
        StringAssert.Contains(next!.Value.Prompt, "Blue");
        Assert.AreEqual(PermissionMode.Plan, next.Value.Mode);
    }
}
