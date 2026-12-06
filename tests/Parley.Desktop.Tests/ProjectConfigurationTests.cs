using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ProjectConfigurationTests
{
    [TestMethod]
    public async Task ProjectOverridesUseTheSessionDirectoryAndKeychain()
    {
        using var temp = new TemporaryDirectory();
        var project = Directory.CreateDirectory(Path.Combine(temp.Path, "project")).FullName;
        var global = Directory.CreateDirectory(Path.Combine(temp.Path, "global")).FullName;
        var settings = Directory.CreateDirectory(Path.Combine(project, ".parley")).FullName;
        var worktree = Directory.CreateDirectory(Path.Combine(settings, "worktrees", "fixture")).FullName;
        await File.WriteAllTextAsync(Path.Combine(global, "mcp.json"),
            """{"mcpServers":{"example":{"transport":"stdio","command":"shadowed","env":{"TOKEN":{"secretRef":"old"}}}}}""");
        await File.WriteAllTextAsync(Path.Combine(settings, "mcp.json"),
            """{"mcpServers":{"example":{"transport":"stdio","command":"fixture","env":{"TOKEN":{"secretRef":"current"}}}}}""");
        await WriteSkillAsync(global, "Global instruction.");
        await WriteSkillAsync(settings, "Project instruction.");
        var secrets = new Secrets();
        var transports = new Transport();
        var service = new ProjectConfigurations(global, secrets, transports);

        var configuration = await service.LoadAsync(project, default);

        CollectionAssert.AreEqual(new[] { "example" }, configuration.Servers.ToArray());
        Assert.IsNull(transports.Launch);
        var skill = new SkillInvocation("fixture");
        StringAssert.Contains(configuration.Skills.PreparePrompt("prompt", skill), "Project instruction.");
        var status = new Progress<McpServerStatus>();
        var scope = (worktree, PermissionMode.Manual, (IProgress<McpServerStatus>)status);
        await using var hub = await service.ConnectAsync(configuration.Mcp!, scope, default);
        var launched = transports.Launch?.Process;
        Assert.IsNotNull(launched);
        Assert.AreEqual("fixture", launched.FileName);
        Assert.AreEqual(worktree, launched.WorkingDirectory);
        Assert.AreEqual("test-only-value", launched.Environment["TOKEN"]);
        CollectionAssert.AreEqual(new[] { "current" }, secrets.Keys);
        var server = hub.Statuses.Single();
        Assert.AreEqual(McpServerState.Ready, server.State, server.Code);
    }

    [TestMethod]
    public async Task ImportKeepsSkillFilesTogetherAndRejectsAnExistingDestination()
    {
        using var temp = new TemporaryDirectory();
        await WriteSkillAsync(temp.Path, "Read references/details.md.");
        var source = Path.Combine(temp.Path, "skills", "fixture");
        var references = Directory.CreateDirectory(Path.Combine(source, "references"));
        var document = Path.Combine(references.FullName, "details.md");
        await File.WriteAllTextAsync(document, "Reference");
        var libraryPath = Path.Combine(temp.Path, "library");
        var library = new ConfigurationLibrary(libraryPath, new OperatingSystemSessionFileLocks());

        var imported = await library.ImportSkillAsync(source, default);
        Assert.AreEqual("fixture", imported);
        var copied = Path.Combine(libraryPath, "skills", imported, "references", "details.md");
        Assert.AreEqual("Reference", await File.ReadAllTextAsync(copied));

        await File.WriteAllTextAsync(document, "Changed");
        await Assert.ThrowsAsync<IOException>(() => library.ImportSkillAsync(source, default));
        Assert.AreEqual("Reference", await File.ReadAllTextAsync(copied));
        Assert.HasCount(0, Directory.GetDirectories(libraryPath, ".skill-import-*"));
    }

    [TestMethod]
    public async Task FilteringUsesTheMcpConfigurationThatWasShownForConsent()
    {
        using var temp = new TemporaryDirectory();
        var local = Directory.CreateDirectory(Path.Combine(temp.Path, ".parley"));
        var configPath = Path.Combine(local.FullName, "mcp.json");
        await File.WriteAllTextAsync(configPath, """
            {"mcpServers":{"keep":{"transport":"stdio","command":"original"},"skip":{"transport":"stdio","command":"unused"}}}
            """);
        var transports = new Transport();
        var secrets = new Secrets();
        var service = new ProjectConfigurations(temp.Path, secrets, transports);
        var original = await service.LoadAsync(temp.Path, default);
        var revision = original.McpSnapshot!.Revision;
        await File.WriteAllTextAsync(configPath, """
            {"mcpServers":{"keep":{"transport":"stdio","command":"updated"}}}
            """);

        var disabled = new[] { "skip" };
        var selected = await original.McpSnapshot.LoadAsync(disabled, default);
        CollectionAssert.AreEqual(new[] { "keep" }, selected.ServerNames.ToArray());
        var progress = new Progress<McpServerStatus>();
        var scope = (temp.Path, PermissionMode.Manual, (IProgress<McpServerStatus>)progress);
        await using var hub = await service.ConnectAsync(selected, scope, default);
        Assert.AreEqual("original", transports.Launch?.Process?.FileName);

        var updated = await service.LoadAsync(temp.Path, default);
        Assert.AreNotEqual(revision, updated.McpSnapshot!.Revision);
        CollectionAssert.AreEqual(new[] { "keep" }, updated.Servers.ToArray());
    }

    private static Task WriteSkillAsync(string scope, string body)
    {
        var folder = Directory.CreateDirectory(Path.Combine(scope, "skills", "fixture"));
        var path = Path.Combine(folder.FullName, "SKILL.md");
        return File.WriteAllTextAsync(path, $"---\nname: fixture\ndescription: Fixture skill\n---\n\n{body}\n");
    }

    private sealed class Secrets : ISecretStore
    {
        public List<string> Keys { get; } = [];

        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken)
        {
            Keys.Add(key);
            return ValueTask.FromResult<string?>("test-only-value");
        }

        public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask DeleteAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Transport : IMcpTransportFactory, IMcpTransport
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public McpLaunch? Launch { get; private set; }
        public Task Closed => _closed.Task;

        public ValueTask<IMcpTransport> ConnectAsync(McpLaunch launch, CancellationToken cancellationToken)
        {
            Launch = launch;
            return ValueTask.FromResult<IMcpTransport>(this);
        }

        public void UseProtocolVersion(string version)
        {
        }

        public Task<JObject> RequestAsync(JObject message, CancellationToken cancellationToken)
        {
            var response = (string?)message["method"] == "initialize"
                ? """{"protocolVersion":"2025-11-25","capabilities":{"tools":{}},"serverInfo":{"name":"fixture","version":"1"}}"""
                : """{"tools":[]}""";
            var result = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = message["id"],
                ["result"] = JObject.Parse(response)
            };
            return Task.FromResult(result);
        }

        public Task NotifyAsync(JObject message, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            _closed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
