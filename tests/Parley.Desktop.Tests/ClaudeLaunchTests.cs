using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Launch;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ClaudeLaunchTests
{
    [TestMethod]
    public void DropsFlagsManagedByParley()
    {
        string[] arguments = ["--verbose", "--model", "opus", "--add-dir", "/tmp/a", "--permission-mode=bypass", "-p", "--debug"];

        var filtered = ClaudeArgumentFilter.Filter(arguments);

        CollectionAssert.AreEqual(new[] { "--add-dir", "/tmp/a", "--debug" }, filtered.ToArray());
    }

    [TestMethod]
    public void BuildsExtraArgumentsAndDirectories()
    {
        var arguments = ClaudeArgumentBuilder.Build("--debug \"--append-system-prompt=Be brief\" --resume abc", ["/work/lib", " "]);

        CollectionAssert.AreEqual(new[] { "--debug", "--append-system-prompt=Be brief", "--add-dir", "/work/lib" }, arguments.ToArray());
    }

    [TestMethod]
    public async Task PassesBytesThroughWhileObservingLines()
    {
        const string text = "{\"a\":1}\n{\"b\":2}\r\npartial";
        var seen = new List<string>();
        await using var source = new MemoryStream(Encoding.UTF8.GetBytes(text));
        await using var tap = new LineTapStream(source, seen.Add);
        var buffer = new byte[3];
        var output = new MemoryStream();
        int read;
        while ((read = await tap.ReadAsync(buffer)) > 0)
        {
            output.Write(buffer, 0, read);
        }

        Assert.AreEqual(text, Encoding.UTF8.GetString(output.ToArray()));
        CollectionAssert.AreEqual(new[] { "{\"a\":1}", "{\"b\":2}" }, seen);
    }

    [TestMethod]
    public void TracksSubagentParentsAndCostDeltas()
    {
        var facts = new ClaudeStreamFacts();
        facts.Accept("""{"type":"assistant","parent_tool_use_id":"task-1","message":{"content":[{"type":"tool_use","id":"read-7","name":"Read"}]}}""");
        facts.Accept("""{"type":"result","total_cost_usd":0.25}""");
        var first = facts.TakeCost();
        facts.Accept("""{"type":"result","total_cost_usd":0.40}""");
        var second = facts.TakeCost();

        Assert.AreEqual("task-1", facts.ParentOf("read-7"));
        Assert.IsNull(facts.ParentOf("other"));
        Assert.AreEqual(0.25m, first);
        Assert.AreEqual(0.15m, second);
        Assert.AreEqual(0m, facts.TakeCost());
    }
}
