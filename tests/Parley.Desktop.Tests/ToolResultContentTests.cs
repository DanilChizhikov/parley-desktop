using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ToolResultContentTests
{
    [TestMethod]
    public void KeepsPlainResultsAsText()
    {
        var content = ToolResultContent.Parse("Plain output");

        Assert.AreEqual("Plain output", content.Text);
        Assert.AreEqual(0, content.Images.Count);
    }

    [TestMethod]
    public void SplitsTextAndBase64Images()
    {
        const string result = """[{"type":"text","text":"Screenshot taken"},{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}}]""";

        var content = ToolResultContent.Parse(result);

        Assert.AreEqual("Screenshot taken", content.Text);
        Assert.AreEqual(1, content.Images.Count);
        Assert.AreEqual(("image/png", "iVBORw0KGgo="), content.Images[0]);
    }

    [TestMethod]
    public void ReadsMcpImageContent()
    {
        const string result = """{"content":[{"type":"image","data":"R0lGOD","mimeType":"image/gif"}]}""";

        var content = ToolResultContent.Parse(result);

        Assert.AreEqual(("image/gif", "R0lGOD"), content.Images.Single());
    }

    [TestMethod]
    public void IgnoresMalformedJson()
    {
        var content = ToolResultContent.Parse("[{\"type\":\"image\"");

        Assert.AreEqual(0, content.Images.Count);
    }
}
