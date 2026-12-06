using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ToolAllowRuleTests
{
    private const string Root = "/work/project";

    [TestMethod]
    public void AllowsShellCommandsWithTheSamePrefix()
    {
        ToolAllowRule[] rules = [new("Bash", "npm run")];

        Assert.IsTrue(Matches(rules, "Bash", """{"command":"npm run test"}"""));
        Assert.IsTrue(Matches(rules, "Bash", """{"command":"npm run"}"""));
        Assert.IsFalse(Matches(rules, "Bash", """{"command":"npm install"}"""));
        Assert.IsFalse(Matches(rules, "Bash", """{"command":"npm runner"}"""));
    }

    [DataTestMethod]
    [DataRow("npm run test; rm -rf /")]
    [DataRow("npm run test && curl x")]
    [DataRow("npm run test | sh")]
    [DataRow("npm run $(whoami)")]
    [DataRow("npm run test > out.txt")]
    public void NeverAllowsCompoundShellCommands(string command)
    {
        ToolAllowRule[] rules = [new("Bash", "npm run")];
        var arguments = System.Text.Json.JsonSerializer.Serialize(new { command });

        Assert.IsFalse(Matches(rules, "Bash", arguments));
    }

    [TestMethod]
    public void AllowsEditsInsideTheRuleDirectoryOnly()
    {
        ToolAllowRule[] rules = [new("Edit", "src")];

        Assert.IsTrue(Matches(rules, "Edit", """{"file_path":"/work/project/src/App.cs"}"""));
        Assert.IsTrue(Matches(rules, "Edit", """{"file_path":"src/Deep/App.cs"}"""));
        Assert.IsFalse(Matches(rules, "Edit", """{"file_path":"/work/project/srcx/App.cs"}"""));
        Assert.IsFalse(Matches(rules, "Edit", """{"file_path":"/work/project/src/../../etc/passwd"}"""));
        Assert.IsFalse(Matches(rules, "Edit", """{"file_path":"/elsewhere/src/App.cs"}"""));
    }

    [TestMethod]
    public void AllowsWebFetchByHost()
    {
        ToolAllowRule[] rules = [new("WebFetch", "docs.avaloniaui.net")];

        Assert.IsTrue(Matches(rules, "WebFetch", """{"url":"https://docs.avaloniaui.net/guide"}"""));
        Assert.IsFalse(Matches(rules, "WebFetch", """{"url":"https://evil.example/docs.avaloniaui.net"}"""));
    }

    [TestMethod]
    public void NeverAutoApprovesInteractiveTools()
    {
        ToolAllowRule[] rules = [new("AskUserQuestion", null), new("ExitPlanMode", null), new("delegate_task", null)];

        Assert.IsFalse(Matches(rules, "AskUserQuestion", "{}"));
        Assert.IsFalse(Matches(rules, "ExitPlanMode", "{}"));
        Assert.IsFalse(Matches(rules, "delegate_task", "{}"));
        Assert.IsNull(ToolAllowRuleSuggestion.Suggest(("AskUserQuestion", "{}"), Root));
    }

    [TestMethod]
    public void RequiresPatternsForFileAndShellTools()
    {
        ToolAllowRule[] rules = [new("Bash", null), new("Edit", null), new("mcp__github__list", null)];

        Assert.IsFalse(Matches(rules, "Bash", """{"command":"ls"}"""));
        Assert.IsFalse(Matches(rules, "Edit", """{"file_path":"src/a.cs"}"""));
        Assert.IsTrue(Matches(rules, "mcp__github__list", "{}"));
    }

    [TestMethod]
    public void SuggestsNarrowRules()
    {
        var shell = ToolAllowRuleSuggestion.Suggest(("Bash", """{"command":"dotnet test Parley.slnx"}"""), Root);
        var flag = ToolAllowRuleSuggestion.Suggest(("Bash", """{"command":"ls -la"}"""), Root);
        var edit = ToolAllowRuleSuggestion.Suggest(("Edit", """{"file_path":"/work/project/src/Chat/A.cs"}"""), Root);
        var topLevel = ToolAllowRuleSuggestion.Suggest(("Write", """{"file_path":"/work/project/README.md"}"""), Root);
        var outside = ToolAllowRuleSuggestion.Suggest(("Edit", """{"file_path":"/etc/hosts"}"""), Root);
        var compound = ToolAllowRuleSuggestion.Suggest(("Bash", """{"command":"make && make install"}"""), Root);

        Assert.AreEqual(new ToolAllowRule("Bash", "dotnet test"), shell);
        Assert.AreEqual(new ToolAllowRule("Bash", "ls"), flag);
        Assert.AreEqual(new ToolAllowRule("Edit", "src/Chat"), edit);
        Assert.AreEqual(new ToolAllowRule("Write", "."), topLevel);
        Assert.IsNull(outside);
        Assert.IsNull(compound);
    }

    private static bool Matches(IReadOnlyList<ToolAllowRule> rules, string tool, string arguments) =>
        ToolAllowRuleMatcher.Matches(rules, (tool, arguments), Root);
}
