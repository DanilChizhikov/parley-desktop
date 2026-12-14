using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class PlanLimitsCacheTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void SharesLimitsBetweenChatsOfTheSameAccount()
    {
        var cache = new PlanLimitsCache();
        var account = new BackendProfile(BackendKind.Claude) { Id = Guid.NewGuid(), Model = "sonnet" };
        var limits = CreateLimits(40);
        cache.Remember(account, limits, Now);

        var otherModel = account with { Model = "opus" };

        Assert.AreSame(limits, cache.Find(otherModel));
    }

    [TestMethod]
    public void KeepsAccountsSeparate()
    {
        var cache = new PlanLimitsCache();
        var claude = new BackendProfile(BackendKind.Claude) { Id = Guid.NewGuid() };
        var codex = new BackendProfile(BackendKind.Codex) { Id = Guid.NewGuid() };
        var limits = CreateLimits(10);
        cache.Remember(claude, limits, Now);

        Assert.IsNull(cache.Find(codex));
        Assert.IsFalse(cache.IsFresh(codex, Now));
    }

    [TestMethod]
    public void ReplacesLimitsOnRefresh()
    {
        var cache = new PlanLimitsCache();
        var account = new BackendProfile(BackendKind.Codex) { Id = Guid.NewGuid() };
        var first = CreateLimits(10);
        var second = CreateLimits(60);
        cache.Remember(account, first, Now);
        var later = Now.AddMinutes(1);
        cache.Remember(account, second, later);

        Assert.AreSame(second, cache.Find(account));
    }

    [TestMethod]
    public void IgnoresMissingLimits()
    {
        var cache = new PlanLimitsCache();
        var account = new BackendProfile(BackendKind.OpenAi) { Id = Guid.NewGuid() };
        cache.Remember(account, null, Now);

        Assert.IsNull(cache.Find(account));
    }

    [TestMethod]
    public void ExpiresFreshnessAfterTwoMinutes()
    {
        var cache = new PlanLimitsCache();
        var account = new BackendProfile(BackendKind.Claude) { Id = Guid.NewGuid() };
        var limits = CreateLimits(25);
        cache.Remember(account, limits, Now);

        var soon = Now.AddSeconds(90);
        var late = Now.AddMinutes(3);

        Assert.IsTrue(cache.IsFresh(account, soon));
        Assert.IsFalse(cache.IsFresh(account, late));
    }

    private static PlanLimitsReported CreateLimits(double used)
    {
        var reset = Now.AddHours(1);
        var window = new PlanLimitWindow(used, reset);
        return new PlanLimitsReported(window, window);
    }
}
