using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatHostTests
{
    [TestMethod]
    public async Task PendingApprovalsAreIndependentAcrossProjectsAndCancellationClearsThePrompt()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var first = new List<PendingApproval>();
        var second = new List<PendingApproval>();
        var hostA = Create(first);
        var hostB = Create(second);
        var call = new ToolCall("same-id", "describe_session", "{}");
        var request = new ApprovalRequest(Guid.NewGuid(), call);
        var approving = hostA.RequestApprovalAsync(request, deadline.Token).AsTask();
        var cancelling = hostB.RequestApprovalAsync(request, cancellation.Token).AsTask();

        first.Single().Respond(new ApprovalDecision(true));
        cancellation.Cancel();

        Assert.IsTrue((await approving).Allowed);
        await Assert.ThrowsAsync<OperationCanceledException>(() => cancelling);
        Assert.HasCount(0, first);
        Assert.HasCount(0, second);
    }

    [TestMethod]
    public void CodexAnswersUseQuestionIds()
    {
        var call = new ToolCall("question", "AskUserQuestion",
            """{"questions":[{"id":"color","question":"Choose a color","options":[{"label":"Blue"}]}]}""");
        var form = new ApprovalForm(call);
        var question = form.Questions.Single();
        var answers = new Dictionary<string, string[]> { [question.Id] = ["Blue"] };

        var decision = form.Answer(answers);

        Assert.AreEqual("Blue", question.Options.Single());
        Assert.AreEqual("""{"answers":{"color":"Blue"}}""", decision.UpdatedArgumentsJson);
    }

    private static ChatHost Create(List<PendingApproval> pending) => new(
        _ => ValueTask.CompletedTask,
        (approval, added) =>
        {
            if (added)
            {
                pending.Add(approval);
            }
            else
            {
                pending.Remove(approval);
            }

            return ValueTask.CompletedTask;
        });
}
