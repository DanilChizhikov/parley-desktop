using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DesignPresentationTests
{
    [TestMethod]
    public void HistoryRetainsProjectIdentityAndOrdersNewestFirst()
    {
        var profile = new BackendProfile(BackendKind.Codex);
        var first = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UnixEpoch) { Title = "Review" };
        var second = first with { Id = Guid.NewGuid(), CreatedAt = first.CreatedAt.AddMinutes(1) };
        var a = new WorkspaceProject("first", profile) { Sessions = [first] };
        var b = new WorkspaceProject("second", profile) { Sessions = [second] };
        WorkspaceProject[] projects = [a, b];

        var rows = HistoryEntry.Search(projects, "review");
        Assert.AreEqual(2, rows.Length);
        Assert.AreEqual(second.Id, rows[0].Session.Id);
        Assert.AreEqual(b.Root, rows[0].Project.Root);
        var filtered = HistoryEntry.Search(projects, "FIRST");
        Assert.AreEqual(first.Id, filtered.Single().Session.Id);
    }

    [TestMethod]
    public void DialogInsetsFollowPrototype()
    {
        Assert.AreEqual(148.8, DialogHost.TopInset(DialogPlacement.Palette, 1240), 0.001);
        Assert.AreEqual(64d, DialogHost.TopInset(DialogPlacement.Top, 1240));
        Assert.AreEqual(24d, DialogHost.TopInset(DialogPlacement.Center, 760));
    }

    [TestMethod]
    public void PatchPreservesSourceLinesResemblingFileHeaders()
    {
        const string patch = "--- a/code\n+++ b/code\n@@ -1 +1 @@\n---count;\n+++count;";
        var diff = UnifiedDiffParser.Parse(patch);
        Assert.AreEqual(1, diff.Added);
        Assert.AreEqual(1, diff.Removed);
        Assert.AreEqual("--count;", diff.Lines[1].Text);
        Assert.AreEqual("++count;", diff.Lines[2].Text);
    }
}
