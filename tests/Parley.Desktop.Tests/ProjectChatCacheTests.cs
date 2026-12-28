using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ProjectChatCacheTests
{
    [TestMethod]
    public async Task EvictionRetainsBothVisibleSessionsWhenNeitherIsRunning()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var transports = new McpTransportFactory(processes, http);
        var secrets = OsSecretStore.Create(processes);
        var configurations = new ProjectConfigurations(temp.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var profile = new BackendProfile(BackendKind.Codex);
        var cache = new ProjectChatCache();
        var chats = new List<ProjectChat>();
        try
        {
            for (var index = 0; index < 6; index++)
            {
                var directory = Directory.CreateDirectory(Path.Combine(temp.Path, index.ToString()));
                var root = directory.FullName;
                var persistence = new ChatPersistence(root, locks);
                var saved = await persistence.CreateAsync(profile, deadline.Token);
                var configuration = await configurations.LoadAsync(root, deadline.Token);
                var access = await persistence.AcquireAsync(saved, deadline.Token);
                var project = (root, saved, persistence);
                Func<BackendProfile, IAgentBackend> backend = _ => throw new InvalidOperationException();
                var runtime = (backend, configurations, configuration);
                var chat = new ProjectChat(project, access, runtime);
                chats.Add(chat);
                cache.Add(chat);
            }

            var selected = chats[0].Session.Id;
            var other = chats[1].Session.Id;
            var evicted = cache.TakeEvictions((selected, other));

            Assert.AreSame(chats[2], evicted.Single());
            Assert.AreSame(chats[0], cache.Find(selected));
            Assert.AreSame(chats[1], cache.Find(other));
            chats[0].LeadPinned = true;
            cache.TakeEvictions((Guid?)null);
            Assert.AreSame(chats[0], cache.Find(selected));
            var parentPersistence = new ChatPersistence(chats[0].Root, locks);
            await using var competing = await parentPersistence.AcquireAsync(chats[0].Session, deadline.Token);
            Assert.IsFalse(competing.IsWritable);
            var generation = chats[0].LeadGeneration;
            var store = new WorkspaceStore(Path.Combine(temp.Path, "profile"), locks);
            await store.UpdateAsync(state => state, deadline.Token);
            await using var takeover = await parentPersistence.TakeoverAsync(competing.ActiveLease!, deadline.Token);
            Assert.IsTrue(takeover.IsWritable);
            Assert.AreNotEqual(generation, takeover.ActiveLease!.Generation);
            var written = false;
            await Assert.ThrowsExactlyAsync<SessionOwnershipException>(() => store.UpdateCheckedAsync(state =>
            {
                written = true;
                return state;
            }, chats[0].EnsureWritableAsync, deadline.Token));
            Assert.IsFalse(written);
        }
        finally
        {
            for (var index = 0; index < chats.Count; index++)
            {
                await chats[index].DisposeAsync();
            }
        }
    }

    [TestMethod]
    public async Task EvictionRespectsRecencyAndReleasesTheLeaseWithoutStoppingAnActiveChat()
    {
        using var temp = new TemporaryDirectory();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var transports = new McpTransportFactory(processes, http);
        var secrets = OsSecretStore.Create(processes);
        var configurations = new ProjectConfigurations(temp.Path, secrets, transports);
        var locks = new OperatingSystemSessionFileLocks();
        var profile = new BackendProfile(BackendKind.Claude);
        var cache = new ProjectChatCache();
        var chats = new List<ProjectChat>();
        try
        {
            for (var index = 0; index < 6; index++)
            {
                var directory = Directory.CreateDirectory(Path.Combine(temp.Path, index.ToString()));
                var root = directory.FullName;
                var persistence = new ChatPersistence(root, locks);
                var saved = await persistence.CreateAsync(profile, deadline.Token);
                var configuration = await configurations.LoadAsync(root, deadline.Token);
                var access = await persistence.AcquireAsync(saved, deadline.Token);
                var project = (root, saved, persistence);
                Func<BackendProfile, IAgentBackend> backend = _ => throw new InvalidOperationException();
                var runtime = (backend, configurations, configuration);
                var chat = new ProjectChat(project, access, runtime);
                chats.Add(chat);
                cache.Add(chat);
            }

            var active = chats[0];
            var selected = chats[5];
            cache.Touch(chats[1].Root);
            var gatePath = Path.Combine(active.Root, ".parley", "session.lock");
            using (var gate = locks.TryAcquire(gatePath))
            {
                Assert.IsNotNull(gate);
                Assert.IsTrue(active.Start("Waiting for the project lock", deadline.Token));
                Assert.AreSame(chats[2], cache.TakeEvictions(selected.Root).Single());
                Assert.AreSame(active, cache.Find(active.Root));
                active.Cancel(force: false);
            }

            var evicted = chats[2];
            await evicted.DisposeAsync();
            var reopened = new ChatPersistence(evicted.Root, locks);
            await using var accessAfterEviction = await reopened.AcquireAsync(evicted.Session, deadline.Token);
            Assert.IsTrue(accessAfterEviction.IsWritable);
            Assert.AreSame(chats[1], cache.Find(chats[1].Root));
            Assert.AreSame(selected, cache.Find(selected.Root));
            await active.DisposeAsync();
            Assert.AreSame(active, cache.TakeEvictions(selected.Root).Single());
        }
        finally
        {
            for (var index = 0; index < chats.Count; index++)
            {
                await chats[index].DisposeAsync();
            }
        }
    }
}
