using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class PreviewBackendTests
{
    [TestMethod]
    public async Task PlanPreviewWaitsForDecisionBeforePublishingOutcome()
    {
        await using var backend = new PreviewBackend(BackendKind.Codex);
        var sink = new InputSink();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var plan = PreviewBackend.Command(PreviewScenario.Plan);
        var context = new SessionContext(Guid.NewGuid(), Path.GetTempPath());
        var request = new TurnRequest(plan, context);
        var turn = backend.RunTurnAsync(request, sink, timeout.Token);
        var call = await sink.Request.Task.WaitAsync(timeout.Token);
        Assert.IsTrue(call.IsPlanReview);
        Assert.IsFalse(turn.IsCompleted);
        Assert.IsFalse(sink.Events.OfType<ToolCompleted>().Any());

        sink.Decision.SetResult(new ApprovalDecision(false));
        await turn;
        Assert.AreEqual("The request was declined.", sink.Events.OfType<ToolCompleted>().Single().Result);
    }

    private sealed class InputSink : IAgentSink
    {
        internal List<BackendEvent> Events { get; } = [];
        internal TaskCompletionSource<ToolCall> Request { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<ApprovalDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask PublishAsync(BackendEvent message, CancellationToken token)
        {
            Events.Add(message);
            return ValueTask.CompletedTask;
        }

        public async ValueTask<ApprovalDecision> RequestApprovalAsync(ToolCall call, CancellationToken token)
        {
            Request.SetResult(call);
            return await Decision.Task.WaitAsync(token);
        }
    }
}
