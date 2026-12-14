using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class ChatHistoryTests
{
    [TestMethod]
    public async Task DeletionKeepsHistoryIfWorkspaceUpdateFails()
    {
        using var directory = new TemporaryDirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        var locks = new OperatingSystemSessionFileLocks();
        var profile = new BackendProfile(BackendKind.OpenAi);
        var persistence = new ChatPersistence(directory.Path, locks);
        var saved = await persistence.CreateAsync(profile, token, (null, false, true));
        var fileStore = new FileSessionStore(directory.Path, DesktopFileSystem.Instance);
        var record = new SessionRecord("notice", Guid.NewGuid()) { Code = "desktop_reasoning", Text = "Saved history" };
        await fileStore.AppendAsync(saved.Id, record, token);

        static Task FailAsync() => throw new IOException("Workspace write failed.");

        await Assert.ThrowsAsync<IOException>(() => persistence.DeleteHistoryAsync(saved, FailAsync, token));
        var entry = (await fileStore.OpenAsync(saved.Id, token)).Id;
        Assert.AreEqual(saved.Id, entry);
        var restored = new List<string?>();
        await foreach (var history in fileStore.ReadHistoryAsync(saved.Id, cancellationToken: token))
        {
            restored.Add(history.Record.Text);
        }

        CollectionAssert.AreEqual(new[] { "Saved history" }, restored);

        await persistence.DeleteHistoryAsync(saved, () => Task.CompletedTask, token);
        await Assert.ThrowsAsync<FileNotFoundException>(async () => await fileStore.OpenAsync(saved.Id, token));
    }
}
