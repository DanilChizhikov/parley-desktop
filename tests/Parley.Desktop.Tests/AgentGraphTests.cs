using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class AgentGraphTests
{
    [TestMethod]
    public void BuildsMainAgentWithNestedSubagents()
    {
        var outer = Agent("outer", """{"subagent_type":"Explore","description":"Map files","prompt":"List folders"}""");
        var inner = Agent("inner", """{"subagent_type":"reviewer","description":"Check","prompt":"Review"}""");
        var read = new ChatLine("SpeakerTool") { Tool = new ChatToolCall("read", "Read") };
        outer.Tool!.Children.Add(read);
        outer.Tool.Children.Add(inner);
        outer.Tool.Result = "Done mapping";
        outer.Tool.Status = ToolRunStatus.Done;

        var nodes = AgentGraphBuilder.Build([outer], ("Main agent", false));

        Assert.AreEqual(3, nodes.Count);
        Assert.AreEqual(AgentGraphBuilder.MainId, nodes[0].Id);
        var explore = nodes.Single(node => node.Id == "outer");
        Assert.AreEqual(AgentGraphBuilder.MainId, explore.ParentId);
        Assert.AreEqual("Explore: Map files", explore.Title);
        Assert.AreEqual("List folders", explore.Prompt);
        Assert.AreEqual("Done mapping", explore.Result);
        Assert.AreEqual(2, explore.ToolCalls);
        Assert.AreEqual("outer", nodes.Single(node => node.Id == "inner").ParentId);
    }

    [TestMethod]
    public void CentersParentsOnTheirChildren()
    {
        AgentNode[] nodes =
        [
            new("main", null, "Main"), new("a", "main", "A"), new("b", "main", "B"), new("c", "b", "C"),
        ];

        var layout = AgentGraphLayout.Layout(nodes);

        Assert.AreEqual(0, layout["main"].X);
        Assert.AreEqual(AgentGraphLayout.ColumnWidth, layout["a"].X);
        Assert.AreEqual(AgentGraphLayout.ColumnWidth * 2, layout["c"].X);
        Assert.AreEqual((layout["a"].Y + layout["b"].Y) / 2, layout["main"].Y);
        Assert.AreEqual(layout["b"].Y, layout["c"].Y);
    }

    private static ChatLine Agent(string id, string arguments)
    {
        var call = new ChatToolCall(id, "Task");
        call.Arguments.Append(arguments);
        return new ChatLine("SpeakerTool") { Tool = call };
    }
}
