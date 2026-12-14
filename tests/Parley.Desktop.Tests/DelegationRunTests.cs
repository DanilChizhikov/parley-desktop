using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DelegationRunTests
{
    [TestMethod]
    public async Task CollectsReviewedResultsInRequestOrderAndExcludesWithheldOutput()
    {
        ChatDelegation[] requests = [new("reviewer", "Review the build"), new("worker", "Summarize the output")];
        var run = new DelegationRun(Guid.NewGuid(), requests);
        var review = run.Steps[0];
        var notes = run.Steps[1];
        notes.Start(Guid.NewGuid());
        notes.Report(new DelegationResult(TurnStatus.Completed, "Private analysis"), review: true);
        review.Start(Guid.NewGuid());
        review.Report(new DelegationResult(TurnStatus.Completed, "The build passed"), review: true);

        Assert.IsFalse(run.CanReturnResults);
        var decision = notes.WaitForReviewAsync(default);
        Assert.IsFalse(decision.IsCompleted);
        Assert.IsTrue(notes.Decide(include: false));
        await decision;
        Assert.IsFalse(run.CanReturnResults);
        Assert.IsTrue(review.Decide(include: true));
        Assert.IsTrue(run.CanReturnResults);

        var result = run.FormatResults();
        StringAssert.Contains(result, "The build passed");
        Assert.IsFalse(result.Contains("Private analysis", StringComparison.Ordinal));
        Assert.IsTrue(result.IndexOf("reviewer", StringComparison.Ordinal) < result.IndexOf("worker", StringComparison.Ordinal));
        run.Finish(TurnStatus.Completed);
        Assert.AreEqual(DelegationStatus.Delivered, run.Snapshot().Rows[0].Status);
        Assert.AreEqual(DelegationStatus.Withheld, run.Snapshot().Rows[1].Status);
    }

    [TestMethod]
    public async Task CancellingAReviewDoesNotPublishItsOutput()
    {
        ChatDelegation[] requests = [new("reviewer", "Review the build")];
        var run = new DelegationRun(Guid.NewGuid(), requests);
        var step = run.Steps.Single();
        step.Start(Guid.NewGuid());
        step.Report(new DelegationResult(TurnStatus.Completed, "Result"), review: true);
        using var cancellation = new CancellationTokenSource();
        var decision = step.WaitForReviewAsync(cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => decision);
        run.Finish(TurnStatus.Cancelled);
        Assert.IsFalse(step.Decide(include: true));
        Assert.IsFalse(run.CanReturnResults);
        Assert.AreEqual(DelegationStatus.Cancelled, run.Snapshot().Rows.Single().Status);
    }

    [TestMethod]
    public void InterruptedSnapshotNeverReoffersReviewOrRelay()
    {
        ChatDelegation[] requests = [new("worker", "Prepare the report")];
        var run = new DelegationRun(Guid.NewGuid(), requests);
        var step = run.Steps.Single();
        var child = Guid.NewGuid();
        step.Start(child);
        step.Report(new DelegationResult(TurnStatus.Completed, "Done"), review: false);

        var interrupted = run.Snapshot().AsInterrupted();
        Assert.AreEqual(child, interrupted.Rows.Single().ChildId);
        Assert.AreEqual(DelegationStatus.Interrupted, interrupted.Rows.Single().Status);
    }
}
