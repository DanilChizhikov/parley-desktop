using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ToolPresentationTests
{
    private const string Root = "/work/project";

    [DataTestMethod]
    [DataRow("Bash", """{"command":"dotnet test","description":"Run the tests"}""", "Run the tests")]
    [DataRow("Bash", """{"command":"dotnet test"}""", "dotnet test")]
    [DataRow("Read", """{"file_path":"/work/project/src/App.cs"}""", "src/App.cs")]
    [DataRow("Edit", """{"file_path":"/elsewhere/App.cs"}""", "/elsewhere/App.cs")]
    [DataRow("Grep", """{"pattern":"TODO","path":"/work/project/src"}""", "TODO in src")]
    [DataRow("Glob", """{"pattern":"**/*.cs"}""", "**/*.cs")]
    [DataRow("WebFetch", """{"url":"https://example.com"}""", "https://example.com")]
    [DataRow("WebSearch", """{"query":"avalonia"}""", "avalonia")]
    [DataRow("Task", """{"description":"Explore the repo","prompt":"long"}""", "Explore the repo")]
    [DataRow("TodoWrite", """{"todos":[{"content":"a"},{"content":"b"}]}""", "2 items")]
    [DataRow("AskUserQuestion", """{"questions":[{"question":"q"}]}""", "1 question(s)")]
    [DataRow("ExitPlanMode", """{"plan":"x"}""", "Plan ready for review")]
    [DataRow("Skill", """{"skill":"review"}""", "review")]
    [DataRow("apply_patch", """{"changes":[{"path":"/work/project/a.cs"},{"path":"/work/project/b.cs"}]}""", "a.cs +1 more")]
    [DataRow("mcp__github__search", """{"q":"issues"}""", "issues")]
    public void DescribesEachToolInOneLine(string name, string arguments, string expected)
    {
        Assert.AreEqual(expected, ToolSummary.Describe(name, arguments, Root));
    }

    [TestMethod]
    public void ShowsServerAndToolForMcpCalls()
    {
        Assert.AreEqual("github · search_issues", ToolClassifier.DisplayName("mcp__github__search_issues"));
        Assert.AreEqual("Read", ToolClassifier.DisplayName("Read"));
        Assert.AreEqual(ToolKind.Mcp, ToolClassifier.Classify("mcp__github__search_issues"));
    }

    [TestMethod]
    public void ExpandsEditsAgentsAndFailuresByDefault()
    {
        Assert.IsTrue(ToolClassifier.ExpandedByDefault(ToolKind.Edit, failed: false));
        Assert.IsTrue(ToolClassifier.ExpandedByDefault(ToolKind.Agent, failed: false));
        Assert.IsTrue(ToolClassifier.ExpandedByDefault(ToolKind.Read, failed: true));
        Assert.IsFalse(ToolClassifier.ExpandedByDefault(ToolKind.Read, failed: false));
        Assert.IsFalse(ToolClassifier.ExpandedByDefault(ToolKind.Shell, failed: false));
    }

    [TestMethod]
    public void TruncatesLongOutputWithRemainingCount()
    {
        var output = new string('x', ToolText.MaxOutput + 25);

        var shown = ToolText.Output(output, finished: true);

        Assert.IsTrue(shown.StartsWith(new string('x', ToolText.MaxOutput), StringComparison.Ordinal));
        StringAssert.Contains(shown, "25 more characters");
    }

    [TestMethod]
    public void DescribesMissingOutput()
    {
        Assert.AreEqual("(no output)", ToolText.Output(string.Empty, finished: true));
        Assert.AreEqual("Running…", ToolText.Output(null, finished: false));
    }

    [TestMethod]
    public void IgnoresMalformedArguments()
    {
        Assert.AreEqual(string.Empty, ToolSummary.Describe("Bash", "{\"command\":", Root));
        Assert.AreEqual(string.Empty, ToolSummary.Describe("Bash", null, Root));
    }

    [DataTestMethod]
    [DataRow(0.2, "1s")]
    [DataRow(42.0, "42s")]
    [DataRow(125.0, "2m 5s")]
    [DataRow(3_720.0, "1h 2m")]
    public void FormatsElapsedSeconds(double seconds, string expected)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        Assert.AreEqual(expected, DurationText.Seconds(duration));
    }

    [TestMethod]
    public void ClassifiesNoticeLevelsFromCodes()
    {
        Assert.AreEqual(NoticeLevel.Error, NoticeLevels.Classify("SpeakerError", null));
        Assert.AreEqual(NoticeLevel.Warning, NoticeLevels.Classify("SpeakerNotice", "codex_deprecation"));
        Assert.AreEqual(NoticeLevel.Error, NoticeLevels.Classify("SpeakerNotice", "mcp_connection_failed"));
        Assert.AreEqual(NoticeLevel.Info, NoticeLevels.Classify("SpeakerNotice", null));
    }
}
