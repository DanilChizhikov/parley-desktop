using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot.Views;

namespace Parley.Desktop.Tests.PersonalDot;

[TestClass]
public sealed class RelayPollScheduleTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
    private static RelayPollTarget Target() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [TestMethod]
    public void FreshSelectedRequestPollsImmediatelyThenBacksOffAndKeepsBackgroundSlot()
    {
        var schedule = new RelayPollSchedule();
        var target = Target();
        schedule.Update(At(0), true, null);
        Assert.IsNull(schedule.TryTake(At(0)));
        schedule.Update(At(0), true, target);
        var first = schedule.TryTake(At(0))!.Value;
        Assert.AreEqual(target, first.Target);
        schedule.Complete(At(.2), first, true);
        Assert.IsNull(schedule.TryTake(At(1)));
        var second = schedule.TryTake(At(1.2))!.Value;
        Assert.AreEqual(target, second.Target);
        schedule.Complete(At(1.2), second, true);
        Assert.IsNull(schedule.TryTake(At(15))!.Value.Target);
        var third = schedule.TryTake(At(20))!.Value;
        Assert.AreEqual(target, third.Target);
        schedule.Complete(At(20), third, true);
        Assert.IsNull(schedule.TryTake(At(21)));
        Assert.AreEqual(target, schedule.TryTake(At(22))!.Value.Target);
        Assert.IsNull(schedule.TryTake(At(60))!.Value.Target);
        var later = schedule.TryTake(At(60))!.Value;
        schedule.Complete(At(60), later, true);
        Assert.IsNull(schedule.TryTake(At(64)));
        Assert.AreEqual(target, schedule.TryTake(At(65))!.Value.Target);
    }

    [TestMethod]
    public void TimerRearmsAtActualDeadlineAfterNetworkCompletionRatherThanSkippingATick()
    {
        var schedule = new RelayPollSchedule();
        var target = Target();
        schedule.Update(At(0), true, target);
        var first = schedule.TryTake(At(0))!.Value;
        schedule.Complete(At(.25), first, true);
        Assert.AreEqual(At(1), schedule.DelayUntilNext(At(.25)));
        Assert.AreEqual(At(.25), schedule.DelayUntilNext(At(1)));
        Assert.AreEqual(target, schedule.TryTake(At(1.25))!.Value.Target);
        schedule.Update(At(1.3), true, null);
        Assert.AreEqual(At(13.7), schedule.DelayUntilNext(At(1.3)));
        Assert.AreEqual(At(.1), schedule.DelayUntilNext(At(14.9)));
        Assert.IsNull(schedule.TryTake(At(15))!.Value.Target);
        Assert.AreEqual(At(15), schedule.DelayUntilNext(At(15)));
    }

    [TestMethod]
    public void FailureBackoffIsBoundedAndFreshRequestDoesNotInheritFailure()
    {
        var schedule = new RelayPollSchedule();
        var first = Target();
        schedule.Update(At(0), true, first);
        var failed = schedule.TryTake(At(0))!.Value;
        schedule.Complete(At(0), failed, false);
        Assert.IsNull(schedule.TryTake(At(1)));
        failed = schedule.TryTake(At(2))!.Value;
        schedule.Complete(At(2), failed, false);
        Assert.IsNull(schedule.TryTake(At(5)));
        var next = first with { RequestId = Guid.NewGuid() };
        schedule.Update(At(5), true, next);
        schedule.Complete(At(5), failed, false); // stale completion cannot throttle new work
        Assert.AreEqual(next, schedule.TryTake(At(5))!.Value.Target);
    }

    [TestMethod]
    public void RepeatedNewSelectionsCannotStarveAnOverdueBackgroundSlot()
    {
        var schedule = new RelayPollSchedule();
        schedule.Update(At(0), true, Target());
        Assert.IsNotNull(schedule.TryTake(At(0))!.Value.Target);
        schedule.Update(At(15), true, Target());
        Assert.IsNotNull(schedule.TryTake(At(15))!.Value.Target);
        schedule.Update(At(16), true, Target());
        Assert.IsNull(schedule.TryTake(At(16))!.Value.Target);
        Assert.IsNotNull(schedule.TryTake(At(16))!.Value.Target);
    }

    [TestMethod]
    public void ReplyOrDisconnectStopsFastPollingAndReactivationIsImmediate()
    {
        var schedule = new RelayPollSchedule();
        var target = Target();
        schedule.Update(At(0), true, target);
        var first = schedule.TryTake(At(0))!.Value;
        schedule.Update(At(.1), true, null);
        schedule.Complete(At(.2), first, true);
        Assert.IsNull(schedule.TryTake(At(1)));
        Assert.IsNull(schedule.TryTake(At(15))!.Value.Target);
        schedule.Update(At(16), false, null);
        Assert.IsNull(schedule.TryTake(At(100)));
        schedule.Update(At(100), true, target with { ConnectionRevision = Guid.NewGuid() });
        Assert.IsNotNull(schedule.TryTake(At(100))!.Value.Target);
    }
}
