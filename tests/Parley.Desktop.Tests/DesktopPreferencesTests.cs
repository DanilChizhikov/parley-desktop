using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DesktopPreferencesTests
{
    [TestMethod]
    public async Task UpdatePreferencesPreserveTheInstalledChannelForOldWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "workspace.json");
        await File.WriteAllTextAsync(path, """{"Projects":[],"Preferences":{"Theme":"Dark"}}""");
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(directory.Path, locks);
        var original = await store.ReadAsync(default);
        Assert.AreEqual(DesktopUpdateChannel.None, original.Preferences.UpdateChannel);
        Assert.IsTrue(original.Preferences.DownloadUpdatesAutomatically);

        await store.UpdateAsync(state => state with
        {
            Preferences = state.Preferences with { UpdateChannel = DesktopUpdateChannel.Preview, DownloadUpdatesAutomatically = false }
        }, default);

        var reopened = await store.ReadAsync(default);
        Assert.AreEqual(DesktopUpdateChannel.Preview, reopened.Preferences.UpdateChannel);
        Assert.IsFalse(reopened.Preferences.DownloadUpdatesAutomatically);
        Assert.AreEqual(DesktopTheme.Dark, reopened.Preferences.Theme);
    }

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

        Assert.IsFalse(original.Preferences.AutoMerge);
        Assert.AreEqual(DesktopTheme.System, original.Preferences.Theme);

        var preferences = new WorkspacePreferences { AutoMerge = true, Theme = DesktopTheme.Dracula };
        await store.UpdateAsync(state => state with { Preferences = preferences }, default);

        var reopened = new WorkspaceStore(root, locks);
        var state = await reopened.ReadAsync(default);
        Assert.AreEqual(preferences, state.Preferences);
    }

    [TestMethod]
    [DataRow("System", "Light")]
    [DataRow("System", "Dark")]
    [DataRow("Dracula", "Dracula")]
    public async Task ExistingThemeNamesLoadAndExplicitChoicesSurviveReopening(string legacyName, string newName)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "workspace.json");
        var legacyJson = $$$"""{"Projects":[],"Preferences":{"Theme":"{{{legacyName}}}","UseWorktrees":false,"AutoMerge":true}}""";
        await File.WriteAllTextAsync(path, legacyJson);
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(directory.Path, locks);
        var existing = await store.ReadAsync(default);
        Assert.AreEqual(legacyName, existing.Preferences.Theme.ToString());

        var theme = Enum.Parse<DesktopTheme>(newName);
        var preferences = existing.Preferences with { Theme = theme };
        await store.UpdateAsync(state => state with { Preferences = preferences }, default);

        var reopened = new WorkspaceStore(directory.Path, locks);
        var saved = await reopened.ReadAsync(default);
        Assert.AreEqual(preferences, saved.Preferences);
        var json = await File.ReadAllTextAsync(path);
        using var document = JsonDocument.Parse(json);
        var savedPreferences = document.RootElement.GetProperty("Preferences");
        Assert.IsFalse(savedPreferences.TryGetProperty("UseWorktrees", out _));
        var themeName = savedPreferences.GetProperty("Theme").GetString();
        Assert.AreEqual(newName, themeName);
    }
}
