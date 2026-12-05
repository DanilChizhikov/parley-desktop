using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DesktopPreferencesTests
{
    [TestMethod]
    public async Task ExistingWorkspacesGetDefaultsAndSavedPreferencesSurviveReopening()
    {
        using var directory = new TemporaryDirectory();
        var root = directory.Path;
        var path = Path.Combine(root, "workspace.json");
        await File.WriteAllTextAsync(path, """{"Projects":[]} """);
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(root, locks);
        var original = await store.ReadAsync(default);

        Assert.IsTrue(original.Preferences.UseWorktrees);
        Assert.IsFalse(original.Preferences.AutoMerge);
        Assert.AreEqual(DesktopTheme.System, original.Preferences.Theme);

        var preferences = new WorkspacePreferences { AutoMerge = true, UseWorktrees = false, Theme = DesktopTheme.Dracula };
        await store.UpdateAsync(state => state with { Preferences = preferences }, default);

        var reopened = new WorkspaceStore(root, locks);
        var state = await reopened.ReadAsync(default);
        Assert.AreEqual(preferences, state.Preferences);
    }
}
