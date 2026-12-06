using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class AutoSkillQueueTests
{
    [TestMethod]
    public void CompletingAnEarlierRequestLeavesTheSameSkillQueuedAgain()
    {
        var profile = new BackendProfile(BackendKind.Codex);
        var session = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow);
        var first = AutoSkillQueue.Enqueue(session, "review source");
        var started = first.PendingAutoSkills!.Select(skill => skill.Id).ToHashSet();

        var skipped = AutoSkillQueue.Skip(first, "review");
        Assert.HasCount(0, skipped.PendingAutoSkills!);
        CollectionAssert.AreEqual(new[] { "review source" }, skipped.Options.AutoSkills.ToArray());

        var requeued = AutoSkillQueue.Enqueue(skipped, "review source");
        var remaining = AutoSkillQueue.RemoveDelivered(requeued.PendingAutoSkills, started);
        Assert.HasCount(1, remaining);
        Assert.AreEqual("review source", remaining[0].Invocation);

        var edited = AutoSkillQueue.Enqueue(requeued, "review tests");
        Assert.HasCount(1, edited.PendingAutoSkills!);
        Assert.AreEqual("review tests", edited.PendingAutoSkills![0].Invocation);
        CollectionAssert.AreEqual(new[] { "review tests" }, edited.Options.AutoSkills.ToArray());
    }

    [TestMethod]
    public void EditingArgumentsPreservesWhetherTheSkillIsQueued()
    {
        var profile = new BackendProfile(BackendKind.Codex);
        var session = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow);
        var queued = AutoSkillQueue.Enqueue(session, "review source");
        var run = queued.PendingAutoSkills!.Single();

        var unchanged = AutoSkillQueue.Edit(queued, run.Invocation);
        Assert.AreEqual(run, unchanged.PendingAutoSkills!.Single());

        var edited = AutoSkillQueue.Edit(queued, "review tests");
        Assert.AreEqual("review tests", edited.PendingAutoSkills!.Single().Invocation);
        Assert.AreNotEqual(run.Id, edited.PendingAutoSkills!.Single().Id);

        var skipped = AutoSkillQueue.Skip(edited, "review");
        var editedWhileSkipped = AutoSkillQueue.Edit(skipped, "review docs");
        Assert.HasCount(0, editedWhileSkipped.PendingAutoSkills!);
        Assert.AreEqual("review docs", editedWhileSkipped.Options.AutoSkills.Single());
    }
}
