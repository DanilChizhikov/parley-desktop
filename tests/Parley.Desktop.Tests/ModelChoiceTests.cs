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
