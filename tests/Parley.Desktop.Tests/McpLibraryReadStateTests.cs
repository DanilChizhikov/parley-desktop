using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Configuration;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class McpLibraryReadStateTests
{
    [TestMethod]
    public async Task ExplicitRefreshAfterCapturedOldReadPublishesOnlyFreshSnapshot()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await RunSerialAsync(VerifyRefreshAsync, timeout.Token);
    }

    private static async Task RunSerialAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken token)
    {
        var scheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, maxConcurrencyLevel: 1);
        try
        {
            await Task.Factory.StartNew(() => operation(token), token, TaskCreationOptions.None, scheduler.ExclusiveScheduler)
                .Unwrap().WaitAsync(token);
        }
        finally
        {
            scheduler.Complete();
        }
    }

    private static async Task<bool> VerifyRefreshAsync(CancellationToken token)
    {
        var state = new McpLibraryReadState();
        var captured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readCount = 0;
        var published = new List<string>();
        var persisted = "old";
        async Task<string> Read()
        {
            readCount++;
            var snapshot = persisted;
            if (readCount == 1)
            {
                captured.SetResult();
                await release.Task.WaitAsync(token);
            }
            return snapshot;
        }
        void Publish() => published.Add(state.Value!);
        var lazy = state.LoadAsync(Read, Publish, token);
        await captured.Task.WaitAsync(token);
        persisted = "new";
        state.Invalidate();
        var refresh = state.LoadAsync(Read, Publish, token);
        var concurrent = state.LoadAsync(Read, Publish, token);
        Assert.IsNull(state.Value);
        release.SetResult();
        await Task.WhenAll(lazy, refresh, concurrent).WaitAsync(token);
        Assert.AreEqual(2, readCount);
        CollectionAssert.AreEqual(new[] { "new" }, published);
        Assert.AreEqual("new", state.Value);
        return true;
    }

    [TestMethod]
    public async Task SavedSnapshotCannotBeOverwrittenByEarlierRead()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await RunSerialAsync(VerifySaveAsync, timeout.Token);
    }

    private static async Task<bool> VerifySaveAsync(CancellationToken token)
    {
        var state = new McpLibraryReadState();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publications = 0;
        async Task<string> Read()
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
            return "old";
        }
        var lazy = state.LoadAsync(Read, () => publications++, token);
        await entered.Task.WaitAsync(token);
        state.Set("saved");
        release.SetResult();
        await lazy.WaitAsync(token);
        Assert.AreEqual("saved", state.Value);
        Assert.AreEqual(0, publications);
        return true;
    }
}
