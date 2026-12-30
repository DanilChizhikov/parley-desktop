using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;

namespace Parley.Desktop.Tests.PersonalDot;

[TestClass]
public sealed class DotTasksPaneProjectionTests
{
    [TestMethod]
    public void MetricsAndFiltersUseOnlyReportedTaskStates()
    {
        var tasks = new[]
        {
            Task("a", "running"), Task("b", "review"), Task("c", "completed"), Task("d", "queued"),
            Task("e", "waiting"), Task("f", "blocked"), Task("g", "retired")
        };
        var counts = DotTaskProjection.Count(tasks);
        Assert.AreEqual(new DotTaskCounts(7, 2, 1, 3, 1), counts);
        CollectionAssert.AreEqual(new[] { "a", "b" }, DotTaskProjection.Filter(tasks, "doing").Select(task => task.TaskId).ToArray());
        CollectionAssert.AreEqual(new[] { "d", "e", "f" }, DotTaskProjection.Filter(tasks, "waiting").Select(task => task.TaskId).ToArray());
        CollectionAssert.AreEqual(new[] { "c" }, DotTaskProjection.Filter(tasks, "done").Select(task => task.TaskId).ToArray());
        CollectionAssert.AreEqual(new[] { "g" }, DotTaskProjection.Filter(tasks, "retired").Select(task => task.TaskId).ToArray());
        Assert.AreEqual("Waiting", DotTaskProjection.Label("waiting"));
        Assert.AreEqual("TaskCompleted", DotTaskProjection.Label("completed"));
        Assert.AreEqual("TaskQueued", DotTaskProjection.Label("queued"));
        Assert.AreEqual("TaskBlocked", DotTaskProjection.Label("blocked"));
    }

    [TestMethod]
    public void NoReportDoesNotInventTasksOrTelemetry()
    {
        var empty = Array.Empty<DotTaskReport>();
        Assert.AreEqual(new DotTaskCounts(0, 0, 0, 0, 0), DotTaskProjection.Count(empty));
        Assert.AreEqual(0, DotTaskProjection.Filter(empty, "all").Count);
        Assert.AreEqual("NotReported", DotTaskProjection.Label("unknown"));
    }

    private static DotTaskReport Task(string id, string state) => new() { TaskId = id, State = state };
}
