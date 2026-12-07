using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Claude;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class BackendSettingsTests
{
    [TestMethod]
    public async Task WorkspaceStoresAReferenceAndChangingEndpointDoesNotCarryTheKey()
    {
        using var temp = new TemporaryDirectory();
        var secrets = new FakeSecrets();
        var settings = new BackendSettings(secrets);
        var profile = new BackendProfile(BackendKind.OpenAi) { Endpoint = "https://api.openai.com/v1", Model = "test" };
        var saved = await settings.SaveAsync(temp.Path, (profile, "example-key", false), CancellationToken.None);
        var store = new WorkspaceStore(temp.Path, new OperatingSystemSessionFileLocks());
        var project = new WorkspaceProject(temp.Path, saved);
        await store.UpdateAsync(state => state.Put(project), CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(temp.Path, "workspace.json"));
        Assert.IsNotNull(saved.SecretReference);
        Assert.DoesNotContain("example-key", json);
        Assert.Contains(saved.SecretReference, json);

        var session = new SavedSession(Guid.NewGuid(), profile with { Model = "original" }, DateTimeOffset.UtcNow);
        var existing = project with { Sessions = [session] };
        var updatedSession = existing.ChangeProfile(saved).Sessions.Single();
        Assert.AreEqual("original", updatedSession.Profile.Model);
        Assert.AreEqual(saved.SecretReference, updatedSession.Profile.SecretReference);

        var otherEndpoint = saved with { Endpoint = "https://example.com/v1" };
        var changed = await settings.SaveAsync(temp.Path, (otherEndpoint, null, false), CancellationToken.None);
        Assert.IsNull(changed.SecretReference);
        Assert.AreEqual("example-key", await secrets.GetAsync(saved.SecretReference, CancellationToken.None));
    }

    [TestMethod]
    public async Task LoopbackCanBeUsedWithoutAKeyButRejectsSendingCredentialsOverHttp()
    {
        var secrets = new FakeSecrets();
        var settings = new BackendSettings(secrets);
        var profile = new BackendProfile(BackendKind.OpenAi)
        {
            Endpoint = "http://127.0.0.1:11434/v1",
            Model = "local-model"
        };

        var anonymous = await settings.SaveAsync("root", (profile, null, false), CancellationToken.None);
        Assert.IsNull(anonymous.SecretReference);
        await Assert.ThrowsExactlyAsync<ArgumentException>(
            () => settings.SaveAsync("root", (profile, "example-key", false), CancellationToken.None));
    }

    [TestMethod]
    public async Task ClaudeGatewayCredentialsAreScopedToTheConfiguredEndpoint()
    {
        var store = new FakeSecrets();
        var settings = new BackendSettings(store);
        var profile = new ClaudeAuthProfile { Method = ClaudeAuthMethod.Gateway, BaseUrl = "https://gateway.example/v1" };
        var credentials = new Dictionary<string, string> { ["authToken"] = "test-auth-token" };
        var first = await settings.SaveClaudeConnectionAsync("profile", (profile, credentials), CancellationToken.None);
        var moved = profile with { BaseUrl = "https://other-gateway.example/v1" };
        var empty = new Dictionary<string, string>();
        var second = await settings.SaveClaudeConnectionAsync("profile", (moved, empty), CancellationToken.None);

        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        Assert.AreNotEqual(first.SecretPrefix, second.SecretPrefix);
        Assert.AreEqual("test-auth-token", await store.GetAsync(first.SecretPrefix + "/authToken", CancellationToken.None));
        Assert.IsNull(await store.GetAsync(second.SecretPrefix + "/authToken", CancellationToken.None));
    }

    [TestMethod]
    [TestCategory("NativeKeychain")]
    public async Task NativeKeychainRoundTrip()
    {
        if (Environment.GetEnvironmentVariable("PARLEY_TEST_KEYCHAIN") != "1")
        {
            Assert.Inconclusive("Set PARLEY_TEST_KEYCHAIN=1 for a runner with an unlocked keychain.");
        }

        var store = OsSecretStore.Create(new DesktopProcessRunner());
        var entry = "desktop-test/" + Guid.NewGuid().ToString("N");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await store.SetAsync(entry, "first", deadline.Token);
            Assert.AreEqual("first", await store.GetAsync(entry, deadline.Token));
            await store.SetAsync(entry, "second", deadline.Token);
            Assert.AreEqual("second", await store.GetAsync(entry, deadline.Token));
        }
        finally
        {
            await store.DeleteAsync(entry, deadline.Token);
        }

        Assert.IsNull(await store.GetAsync(entry, deadline.Token));
    }

    private sealed class FakeSecrets : ISecretStore
    {
        private readonly Dictionary<string, string> _entries = new();

        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_entries.GetValueOrDefault(key));

        public ValueTask SetAsync(string key, string value, CancellationToken cancellationToken)
        {
            _entries[key] = value;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteAsync(string key, CancellationToken cancellationToken)
        {
            _entries.Remove(key);
            return ValueTask.CompletedTask;
        }
    }
}
