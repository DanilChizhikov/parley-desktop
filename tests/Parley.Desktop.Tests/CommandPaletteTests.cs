using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class CommandPaletteTests
{
    [TestMethod]
    public void SearchUsesWorkspaceMetadataForInactiveAndRunningSessions()
    {
        var root = Path.Combine(Path.GetTempPath(), "Atlas");
        var backend = new BackendProfile(BackendKind.Codex);
        var active = new SavedSession(Guid.NewGuid(), backend, DateTimeOffset.UnixEpoch) { Title = "Fix interop" };
        var old = new SavedSession(Guid.NewGuid(), backend, DateTimeOffset.UnixEpoch);
        var project = new WorkspaceProject(root, backend) { Sessions = [old, active] };
        var workspace = new WorkspaceState { Projects = [project] };
        var index = new CommandPaletteIndex(workspace, _ => (active.Id, ProjectStatus.Running), (false, true));

        Assert.AreEqual(active.Id, index.Search("INTEROP atlas codex running").Single().Session);
        Assert.AreEqual(old.Id, index.Search("atlas idle").Single().Session);
        Assert.IsTrue(index.Search("no matching title").Length == 0);
        Assert.IsNull(index.Search("new chat").Single().Project);

        var projects = new CommandPaletteIndex(workspace, _ => throw new InvalidOperationException(), (true, true));
        Assert.AreEqual(root, projects.Search("Atlas").Single().Project);
        Assert.IsNull(projects.Search("Atlas").Single().Session);
    }

    [TestMethod]
    public void GeneratedTitleIsBoundedAndPreservesUnicode()
    {
        Assert.AreEqual("Fix the tests", SavedSession.TitleFromPrompt("\nFix the tests\r\n"));
        var prefix = new string('x', 58);
        var title = SavedSession.TitleFromPrompt(prefix + "😀 later");
        Assert.AreEqual(prefix + "…", title);
    }
}
