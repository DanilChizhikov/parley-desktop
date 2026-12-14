using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class RolePresetTests
{
    [TestMethod]
    public async Task ReadsUnityRoleMetadataAndUsesTheLastOverride()
    {
        using var folder = new TemporaryDirectory();
        var library = Directory.CreateDirectory(Path.Combine(folder.Path, "skills", "reviewer"));
        var custom = Directory.CreateDirectory(Path.Combine(folder.Path, "roles", "team"));
        var libraryFile = Path.Combine(library.FullName, "SKILL.md");
        var customFile = Path.Combine(custom.FullName, "review.md");
        await File.WriteAllTextAsync(libraryFile, """
            ---
            name: reviewer
            preferred_provider: current
            model: current
            ---
            Use the library instructions.
            """);
        await File.WriteAllTextAsync(customFile, """
            ---
            name: reviewer
            description: >-
              Review team changes
              and report findings.
            preferred_provider: "My Codex"
            model: team-model
            handoff_mode: auto
            allowed_targets:
              - skill:worker
              - 'fixture'
            extension: { nested: [true, false] }
            ---
            Read the checklist at ${CLAUDE_SKILL_DIR}/review.md.
            """);

        var path = Path.Combine(folder.Path, "skills");
        var customRoot = Path.Combine(folder.Path, "roles");
        var catalog = await RolePresetCatalog.ReadAsync(path, customRoot, default);
        var role = catalog.Roles["reviewer"];
        Assert.AreEqual("Review team changes and report findings.", role.Description);
        Assert.AreEqual("My Codex", role.PreferredProvider);
        Assert.AreEqual("team-model", role.Model);
        Assert.AreEqual(RoleHandoffMode.Auto, role.HandoffMode);
        CollectionAssert.AreEqual(new[] { "worker", "fixture" }, role.AllowedTargets.ToArray());
        StringAssert.Contains(role.Instructions, custom.FullName);
        var overridden = new[] { RegularPath.Check(libraryFile, directory: false), RegularPath.Check(customFile, directory: false) };
        CollectionAssert.AreEqual(overridden, catalog.Overrides.ToArray());
    }

    [TestMethod]
    public void RoleProviderResolutionRejectsAmbiguousProfilesAndMissingModels()
    {
        var active = new BackendProfile(BackendKind.Codex) { Name = "Current", Model = "active-model", Effort = "high" };
        var alternate = new BackendProfile(BackendKind.Codex) { Id = Guid.NewGuid(), Name = "Alternate" };
        var candidates = new[] { active, alternate };
        var role = new RolePreset("fixture", "Fixture", "Read the checklist.") { PreferredProvider = "codex", Model = "current" };

        Assert.IsNull(role.ResolveProfile(active, candidates).Profile);
        Assert.AreEqual("RoleProviderAmbiguous", role.ResolveProfile(active, candidates).Error);

        var selected = role with { PreferredProvider = alternate.Id.ToString() };
        Assert.AreEqual("RoleModelRequired", selected.ResolveProfile(active, candidates).Error);
        var withModel = selected with { Model = "team-model" };
        var resolved = withModel.ResolveProfile(active, candidates).Profile;
        Assert.IsNotNull(resolved);
        Assert.AreEqual(alternate.Id, resolved.Id);
        Assert.AreEqual("team-model", resolved.Model);
        Assert.IsNull(alternate.Model);
    }

    [TestMethod]
    public async Task RoleInstructionsAndTargetPermissionsSurviveWorkspaceReload()
    {
        using var folder = new TemporaryDirectory();
        var role = new RolePreset("fixture", "Fixture", "Read the checklist.")
        {
            AllowedTargets = ["reviewer"],
            HandoffMode = RoleHandoffMode.AskApproval
        };
        var profile = new BackendProfile(BackendKind.Codex);
        var session = new SavedSession(Guid.NewGuid(), profile, DateTimeOffset.UtcNow) { Role = role.Name, RolePreset = role };
        var project = new WorkspaceProject(folder.Path, profile) { Sessions = [session] };
        var locks = new OperatingSystemSessionFileLocks();
        var store = new WorkspaceStore(folder.Path, locks);
        await store.UpdateAsync(state => state.Put(project), default);

        var read = await store.ReadAsync(default);
        var restored = read.Projects.Single().Sessions.Single().RolePreset;
        Assert.IsNotNull(restored);
        Assert.AreEqual("Read the checklist.", restored.Instructions);
        Assert.AreEqual(RoleHandoffMode.AskApproval, restored.HandoffMode);
        CollectionAssert.AreEqual(new[] { "reviewer" }, restored.AllowedTargets.ToArray());
    }

    [TestMethod]
    public void DelegationAcceptsOnlyTargetsFromItsRole()
    {
        var routed = new List<ChatDelegation>();
        Action<ChatDelegation> submit = routed.Add;
        var targets = new[] { "project-reviewer" };
        var tools = new DesktopSessionTools((submit, targets));
        var match = new ToolCall("x", DesktopSessionTools.DelegateTask, """{"role":"project-reviewer","prompt":"Review the build logs"}""");
        var other = new ToolCall("y", DesktopSessionTools.DelegateTask, """{"role":"worker","prompt":"Review the build logs"}""");

        Assert.IsTrue(tools.ValidateArguments(match));
        Assert.IsFalse(tools.ValidateArguments(other));
        var definition = tools.Tools.Single(tool => tool.Name == DesktopSessionTools.DelegateTask);
        Assert.AreEqual(ToolEffect.UserInput, definition.Effect);
    }
}
