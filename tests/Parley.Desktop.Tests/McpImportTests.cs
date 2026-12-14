using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class McpImportTests
{
    [TestMethod]
    public void ReadsGlobalAndActiveProjectOnlyAndKeepsUnsupportedEntriesVisible()
    {
        const string input = """
            {"mcpServers":{"tools":{"command":"node","args":["a b","--stdio"]},"old":{"type":"sse","url":"https://old"}},
            "projects":{"/active":{"mcpServers":{"tools":{"type":"http","url":"https://local.example/mcp"}}},
            "/other":{"mcpServers":{"ignored":{"command":"other"}}}}}
            """;
        var entries = McpImportReader.Parse(input, false, "/active");

        Assert.HasCount(2, entries);
        Assert.IsTrue(entries.Single(item => item.Name == "tools").Draft!.Remote);
        Assert.IsNull(entries.Single(item => item.Name == "old").Draft);
    }

    [TestMethod]
    public void CodexTablesPreserveArgumentsAndHeadersAndRejectMissingVariables()
    {
        const string toml = """
            [mcp_servers.tool]
            command = "npx"
            args = ["-y", "two words"]
            [mcp_servers.tool.env]
            TOKEN = "private"
            [mcp_servers.docs]
            url = "https://example.test/mcp"
            http_headers = { Authorization = "Bearer private" }
            [mcp_servers.missing]
            url = "https://example.test/mcp"
            bearer_token_env_var = "PARLEY_TEST_UNAVAILABLE_7F1B"
            """;
        var entries = McpImportReader.Parse(toml, true, null);

        Assert.HasCount(3, entries);
        Assert.AreEqual("-y \"two words\"", entries[0].Draft!.Arguments);
        Assert.IsTrue(entries[0].Draft!.Variables.Single().Secret);
        Assert.IsTrue(entries[1].Draft!.Remote);
        Assert.AreEqual("Authorization", entries[1].Draft!.Variables.Single().Name);
        Assert.AreEqual("ImportMissingEnvironment", entries[2].Error);
    }

    [TestMethod]
    public void RejectsUnsupportedOrUnsafeEntriesIndependently()
    {
        const string json = """
            {"mcpServers":{"a":{"url":"https://example.test/mcp?token=bad"},"b":{"command":"node","args":["--token","bad"]},
            "c":{"command":"node","args":[5]},"d":{"command":"node","args":["a b"]},"e":{"command":"node","cwd":"/external"}}}
            """;
        var entries = McpImportReader.Parse(json, false, null);

        Assert.AreEqual("d", entries.Single(entry => entry.Draft != null).Name);
        Assert.IsTrue(entries.Where(entry => entry.Draft == null).All(entry => entry.Error != null));
    }

    [TestMethod]
    public async Task ImportWritesOneDocumentWithReferencesAndRollsBackOnConflict()
    {
        using var temp = new TemporaryDirectory();
        var locks = new OperatingSystemSessionFileLocks();
        var library = new ConfigurationLibrary(temp.Path, locks);
        var secrets = new MemorySecrets();
        var importer = new McpImporter(library, secrets);
        var initial = await library.ReadServersAsync(default);
        const string input = """
            {"mcpServers":{"tool":{"command":"node","env":{"API_KEY":"private"}},"docs":{"type":"http","url":"https://docs.example/mcp"}}}
            """;
        var entries = McpImportReader.Parse(input, false, null);
        var drafts = entries.Select(item => item.Draft!).ToArray();
        await importer.SaveAsync(initial, drafts, default);
        var saved = await library.ReadServersAsync(default);

        Assert.IsFalse(saved.Contains("private", StringComparison.Ordinal));
        Assert.HasCount(2, McpServerDocument.Names(saved));
        var reference = McpServerDocument.SecretReferences(saved, "tool").Single();
        Assert.AreEqual("private", secrets.Values[reference]);
        await Assert.ThrowsAsync<IOException>(() => importer.SaveAsync(initial, drafts, default));
        Assert.HasCount(1, secrets.Values);
        Assert.AreEqual(saved, await library.ReadServersAsync(default));
    }

    [TestMethod]
    public void ProjectDefaultsDoNotChangeAnUnrelatedProject()
    {
        var profile = new BackendProfile(BackendKind.Claude);
        var first = new WorkspaceProject("first", profile) { DisabledProjectServers = ["docs"] };
        var second = new WorkspaceProject("second", profile);
        var state = new WorkspaceState { Projects = [first, second] };

        Assert.HasCount(1, state.DefaultsFor(first).DisabledServers);
        Assert.IsEmpty(state.DefaultsFor(second).DisabledServers);
        var enabled = state.WithServerDefaults(first.Root, ["docs"], []);
        var updated = enabled.Find(first.Root);
        Assert.IsEmpty(enabled.DefaultsFor(updated).DisabledServers);
        Assert.IsEmpty(enabled.DefaultChatOptions.DisabledServers);
    }

    private sealed class MemorySecrets : ISecretStore
    {
        internal Dictionary<string, string> Values { get; } = [];

        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken) => ValueTask.FromResult(Values.GetValueOrDefault(key));

        public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken)
        {
            Values.Add(key, value);
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteAsync(string key, CancellationToken cancellationToken)
        {
            Values.Remove(key);
            return ValueTask.CompletedTask;
        }
    }
}
