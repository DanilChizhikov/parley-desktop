using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Configuration;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class McpServerFormTests
{
    [DataTestMethod]
    [DataRow("my-server", false, "npx", null)]
    [DataRow("bad name", false, "npx", "McpNameInvalid")]
    [DataRow("", false, "npx", "McpNameInvalid")]
    [DataRow("taken", false, "npx", "McpNameTaken")]
    [DataRow("local", false, " ", "McpCommandRequired")]
    [DataRow("remote", true, "ftp://example.com", "McpUrlRequired")]
    [DataRow("remote", true, "https://example.com/mcp", null)]
    public void ValidatesServerDrafts(string name, bool remote, string address, string? expected)
    {
        var draft = new McpServerDraft(name, remote, address);

        Assert.AreEqual(expected, McpServerValidation.Validate(draft, ["taken"]));
    }

    [TestMethod]
    public void RejectsEmptyOrRepeatedVariableNames()
    {
        var empty = new McpServerDraft("server", false, "npx") { Variables = [new McpVariable(" ", "x", false)] };
        var twice = new McpServerDraft("server", false, "npx") { Variables = [new McpVariable("A", "1", false), new McpVariable("A", "2", false)] };

        Assert.AreEqual("McpVariableNameRequired", McpServerValidation.Validate(empty, []));
        Assert.AreEqual("McpVariableDuplicate", McpServerValidation.Validate(twice, []));
    }

    [TestMethod]
    public void SplitsArgumentsRespectingQuotes()
    {
        var arguments = CommandLineSplitter.Split("-y  @scope/server \"/path with spaces\" --flag=1");

        CollectionAssert.AreEqual(new[] { "-y", "@scope/server", "/path with spaces", "--flag=1" }, arguments.ToArray());
        Assert.AreEqual("-y @scope/server \"/path with spaces\" --flag=1", CommandLineSplitter.Join(arguments));
    }

    [TestMethod]
    public void WritesAndReadsServersWithSecretReferences()
    {
        var draft = new McpServerDraft("github", false, "npx")
        {
            Arguments = "-y @modelcontextprotocol/server-github",
            Variables = [new McpVariable("GITHUB_TOKEN", string.Empty, true) { SecretReference = "mcp/abc" }, new McpVariable("LEVEL", "debug", false)]
        };

        var json = McpServerDocument.Write(null, (null, draft));
        var read = McpServerDocument.Read(json, "github");

        Assert.IsNotNull(read);
        Assert.AreEqual("npx", read.Address);
        Assert.AreEqual("-y @modelcontextprotocol/server-github", read.Arguments);
        Assert.AreEqual("mcp/abc", read.Variables[0].SecretReference);
        Assert.AreEqual("debug", read.Variables[1].Value);
        CollectionAssert.AreEqual(new[] { "mcp/abc" }, McpServerDocument.SecretReferences(json, "github").ToArray());
        Assert.AreEqual("npx -y @modelcontextprotocol/server-github", McpServerDocument.Detail(json, "github"));
    }

    [TestMethod]
    public void RenamesAndRemovesServers()
    {
        var first = McpServerDocument.Write(null, (null, new McpServerDraft("old", true, "https://a.example/mcp")));

        var renamed = McpServerDocument.Write(first, ("old", new McpServerDraft("new", true, "https://a.example/mcp")));
        var removed = McpServerDocument.Remove(renamed, "new");

        CollectionAssert.AreEqual(new[] { "new" }, McpServerDocument.Names(renamed).ToArray());
        Assert.AreEqual(0, McpServerDocument.Names(removed).Count);
    }
}
