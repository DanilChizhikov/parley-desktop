using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Configuration;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ClaudeProjectSkillsTests
{
    [TestMethod]
    public void ListsTheProjectsClaudeSkillsWithTheirFrontmatter()
    {
        using var temp = new TemporaryDirectory();
        Write(temp.Path, "docs-and-pr", """
            ---
            name: docs-and-pr
            description: >
              Prepares a branch
              for a pull request.
            argument-hint: "[--dev]"
            ---

            Body.
            """);
        Write(temp.Path, "review", """
            ---
            description: "Reviews the branch."
            ---
            Body.
            """);
        Directory.CreateDirectory(Path.Combine(ClaudeProjectSkills.SkillsDirectory(temp.Path), "empty"));

        var skills = ClaudeProjectSkills.Load(temp.Path);

        Assert.HasCount(2, skills);
        Assert.AreEqual(new ClaudeProjectSkill("docs-and-pr", "Prepares a branch for a pull request.", "docs-and-pr"), skills[0]);
        Assert.AreEqual(new ClaudeProjectSkill("review", "Reviews the branch.", "review"), skills[1]);
    }

    [TestMethod]
    public void AProjectWithoutClaudeSkillsListsNone()
    {
        using var temp = new TemporaryDirectory();

        Assert.IsEmpty(ClaudeProjectSkills.Load(temp.Path));
    }

    [TestMethod]
    public void BuildsAPluginWithOnlyTheEnabledSkillsAndANewPathForANewSelection()
    {
        using var temp = new TemporaryDirectory();
        var project = Path.Combine(temp.Path, "project");
        Write(project, "alpha", "---\nname: alpha\ndescription: A.\n---\nA.");
        Write(project, "beta", "---\nname: beta\ndescription: B.\n---\nB.");
        var plugins = Path.Combine(temp.Path, "plugins");
        var session = Guid.NewGuid();
        var skills = ClaudeProjectSkills.Load(project);

        var both = ClaudeProjectSkills.PreparePlugin(plugins, session, (project, project), skills)!;
        var again = ClaudeProjectSkills.PreparePlugin(plugins, session, (project, project), skills)!;
        var onlyAlpha = ClaudeProjectSkills.PreparePlugin(plugins, session, (project, project), [skills[0]])!;

        Assert.AreEqual(both, again);
        Assert.AreNotEqual(both, onlyAlpha);
        Assert.IsTrue(File.Exists(Path.Combine(onlyAlpha, ".claude-plugin", "plugin.json")));
        Assert.IsTrue(File.Exists(Path.Combine(onlyAlpha, "skills", "alpha", "SKILL.md")));
        Assert.IsFalse(Directory.Exists(Path.Combine(onlyAlpha, "skills", "beta")));
        Assert.IsFalse(Directory.Exists(both), "the previous selection's plugin is removed");
        Assert.IsTrue(File.Exists(Path.Combine(ClaudeProjectSkills.SkillsDirectory(project), "beta", "SKILL.md")),
            "removing a plugin never touches the project's skills");
        Assert.IsNull(ClaudeProjectSkills.PreparePlugin(plugins, session, (project, project), []));
    }

    [TestMethod]
    public void AWorktreeChatLinksTheWorktreesCopyOfASkill()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "root");
        var worktree = Path.Combine(temp.Path, "worktree");
        Write(root, "alpha", "---\nname: alpha\ndescription: Root.\n---\nRoot.");
        Write(worktree, "alpha", "---\nname: alpha\ndescription: Worktree.\n---\nWorktree.");

        var plugin = ClaudeProjectSkills.PreparePlugin(Path.Combine(temp.Path, "plugins"), Guid.NewGuid(), (root, worktree),
            ClaudeProjectSkills.Load(root))!;

        StringAssert.Contains(File.ReadAllText(Path.Combine(plugin, "skills", "alpha", "SKILL.md")), "Worktree.");
    }

    [TestMethod]
    public void TurnedOffSkillsArePartOfTheChatOptions()
    {
        var first = new ChatOptions { DisabledClaudeSkills = ["alpha"] };

        Assert.IsTrue(first.Matches(new ChatOptions { DisabledClaudeSkills = ["alpha"] }));
        Assert.IsFalse(first.Matches(new ChatOptions()));
    }

    private static void Write(string root, string folder, string text)
    {
        var directory = Path.Combine(ClaudeProjectSkills.SkillsDirectory(root), folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "SKILL.md"), text);
    }
}
