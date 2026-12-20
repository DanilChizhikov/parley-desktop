using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ModelChoiceTests
{
    [TestMethod]
    public void PersistentKeepsTheLastFixedLevelAndDoesNotLeakAcrossModels()
    {
        var astra = new BackendModel("astra", "Astra", null) { ReasoningEfforts = ["low", "high"], SupportsPersistent = true };
        var sol = new BackendModel("sol", "Sol", null) { ReasoningEfforts = ["low", "high"] };
        var catalog = new BackendModelCatalog([astra, sol], ["low", "high"]);
        var profile = new BackendProfile(BackendKind.Codex) { Model = "astra", Effort = "high", Persistent = true };
        var state = new WorkspaceState().Remember(profile);
        var json = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<WorkspaceState>(json)!;
        var saved = restored.LastChoice(new BackendProfile(BackendKind.Codex));
        Assert.AreEqual(profile, ModelChoice.Normalize(saved, catalog));
        Assert.AreEqual("persistent", ModelChoice.CodexEffort(saved));
        var switched = ModelChoice.Normalize(saved with { Model = "sol" }, catalog);
        Assert.IsFalse(switched.Persistent);
        Assert.AreEqual("high", ModelChoice.CodexEffort(switched));
        Assert.IsFalse(ModelChoice.Normalize(saved with { Model = null }, catalog).Persistent);
        Assert.AreEqual("Light", ModelChoice.Label("low", BackendKind.Codex));
    }

    [TestMethod]
    public void ClaudeModesMigrateAndRoundTripIndependently()
    {
        var model = new BackendModel("opus", "Opus", null) { ReasoningEfforts = ["low", "xhigh", "max"], SupportsUltracode = true };
        var catalog = new BackendModelCatalog([model], []);
        var legacy = new BackendProfile(BackendKind.Claude) { Model = "opus", Effort = "ultracode" };
        var selected = ModelChoice.Normalize(legacy, catalog);
        Assert.AreEqual("xhigh", selected.Effort);
        Assert.IsTrue(selected.Ultracode);
        var low = selected with { Effort = "low" };
        var state = new WorkspaceState().Remember(low);
        var json = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<WorkspaceState>(json)!;
        Assert.AreEqual(low, restored.LastChoice(legacy));
        Assert.IsFalse(ModelChoice.Normalize(low with { Model = "unknown" }, catalog).Ultracode);
        Assert.AreEqual("Low", ModelChoice.Label("low", BackendKind.Claude));
        Assert.AreEqual("Extra High", ModelChoice.Label("xhigh"));
    }

    [TestMethod]
    public void SavedModesStayActiveUntilTheCatalogIsAvailable()
    {
        var codex = new BackendProfile(BackendKind.Codex) { Model = "astra", Effort = "high", Persistent = true };
        var claude = new BackendProfile(BackendKind.Claude) { Model = "opus", Effort = "max", Ultracode = true };
        var savedCodex = ModelChoice.Normalize(codex, null);
        var savedClaude = ModelChoice.Normalize(claude, null);

        Assert.AreEqual(codex, savedCodex);
        Assert.AreEqual("persistent", ModelChoice.CodexEffort(savedCodex));
        Assert.AreEqual(claude, savedClaude);
        Assert.IsFalse(ModelChoice.SelectModel(savedCodex, "other", null).Persistent);
        Assert.IsFalse(ModelChoice.SelectModel(savedClaude, "other", null).Ultracode);
    }

    [TestMethod]
    public async Task LateCatalogFromAnotherExecutableHasASeparateKey()
    {
        var original = new BackendProfile(BackendKind.Claude) { Id = Guid.NewGuid(), Executable = "old-claude" };
        var current = original with { Executable = "new-claude" };
        var oldKey = MainWindow.CatalogKey(original);
        var currentKey = MainWindow.CatalogKey(current);
        var oldAnswer = new TaskCompletionSource<BackendModelCatalog>();
        var oldModel = new BackendModel("opus", "Opus", null);
        var newModel = oldModel with { SupportsUltracode = true };
        var oldCatalog = new BackendModelCatalog([oldModel], ["xhigh"]);
        var newCatalog = new BackendModelCatalog([newModel], ["xhigh"]);
        var catalogs = new[] { (currentKey, newCatalog) }.ToDictionary(entry => entry.currentKey, entry => entry.newCatalog);
        var pending = ReceiveOldCatalogAsync();
        oldAnswer.SetResult(oldCatalog);
        await pending;
        var edited = current with { Model = "opus", Effort = "xhigh" };

        Assert.AreEqual(currentKey, MainWindow.CatalogKey(edited));
        Assert.AreSame(newCatalog, catalogs[MainWindow.CatalogKey(current)]);

        async Task ReceiveOldCatalogAsync()
        {
            catalogs[oldKey] = await oldAnswer.Task;
        }
    }

    [TestMethod]
    public void ProfileChoicesRoundTripWithoutCopyingOtherSettings()
    {
        var first = new BackendProfile(BackendKind.Codex) { Id = Guid.NewGuid(), Model = "m", Effort = "high" };
        var next = first with { Model = null, Effort = null, Name = "new name" };
        var state = new WorkspaceState().Remember(first);
        var json = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<WorkspaceState>(json)!;
        Assert.AreEqual(first with { Name = "new name" }, restored.LastChoice(next));
        var other = next with { Id = Guid.NewGuid() };
        Assert.AreEqual(other, restored.LastChoice(other));
    }

    [TestMethod]
    public void ModelSpecificLevelsOverrideTheProviderCatalog()
    {
        var model = new BackendModel("small", "Small", null) { ReasoningEfforts = ["low"] };
        var catalog = new BackendModelCatalog([model], ["low", "high", "ultra"]);
        var profile = new BackendProfile(BackendKind.Codex) { Model = "small", Effort = "ultra" };
        Assert.IsNull(ModelChoice.Normalize(profile, catalog).Effort);
        Assert.AreEqual("Ultra Code", ModelChoice.Label("ultracode"));
        Assert.IsEmpty(ModelChoice.Levels(new BackendProfile(BackendKind.OpenAi), catalog));
    }
}
