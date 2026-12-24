using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;
using System.Text.Json;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ChatImageDurabilityTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC";

    [TestMethod]
    public async Task RecordsImagesWhileProviderTurnIsStillInProgress()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await DialogTests.RunAsync(() => VerifyDurabilityAsync(token), token);
    }

    private static async Task<bool> VerifyDurabilityAsync(CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var secrets = OsSecretStore.Create(processes);
        var transport = new McpTransportFactory(processes, http);
        var configurations = new ProjectConfigurations(folder.Path, secrets, transport);
        var locks = new OperatingSystemSessionFileLocks();
        var persistence = new ChatPersistence(folder.Path, locks);
        var profile = new BackendProfile(BackendKind.Claude);
        var configuration = await configurations.LoadAsync(folder.Path, token);
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new WaitingBackend();
        Func<BackendProfile, IAgentBackend> factory = _ => backend;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (factory, configurations, configuration));
        var bytes = Convert.FromBase64String(Png);
        var source = Path.Combine(folder.Path, "capture.png");
        await File.WriteAllBytesAsync(source, bytes, token);
        var attachment = new ChatAttachment("reference.png", null, new TurnImage("image/png", bytes));
        var submission = new ChatSubmission("Capture", profile, PermissionMode.Manual) { Attachments = [attachment] };
        Assert.IsTrue(chat.Start(submission, token));
        await backend.Captured.Task.WaitAsync(token);
        Assert.IsTrue(chat.IsRunning);
        var records = new List<SessionRecord>();
        await foreach (var entry in access.ReadHistoryAsync(cancellationToken: token))
        {
            records.Add(entry.Record);
        }

        Assert.IsFalse(records.Any(record => record.Kind == "turn_finished"));
        Assert.HasCount(2, records.Where(record => record.Code == "desktop_tool_images").ToArray());
        var user = records.Single(record => record.Code == "desktop_attachments");
        Assert.IsFalse(user.Text!.Contains(Png, StringComparison.Ordinal));
        var gallery = chat.Transcript.Lines.Single(line => line.Label == "SpeakerImages");
        Assert.HasCount(2, gallery.Attachments);
        Assert.IsTrue(gallery.Attachments.All(image => image.AssetId is not null && image.ImageData is null));
        var inline = chat.Transcript.Lines.Single(line => line.Tool?.Id == "inline");
        Assert.IsFalse(inline.Content.ToString().Contains(Png, StringComparison.Ordinal));
        Assert.IsFalse(inline.Tool!.Result!.Contains(Png, StringComparison.Ordinal));
        File.Delete(source);
        CollectionAssert.AreEqual(bytes, await gallery.Attachments[0].LoadOriginalAsync(token));
        var store = persistence.Images(saved.Id);
        var metadata = records.First(record => record.Code == "desktop_tool_images");
        var restored = JsonSerializer.Deserialize<AttachmentPreview[]>(metadata.Text!)!.Single() with { Storage = store };
        CollectionAssert.AreEqual(bytes, await restored.LoadOriginalAsync(token));
        backend.Release.SetResult();
        while (chat.IsRunning)
        {
            await Task.Delay(10, token);
        }
        Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
        return true;
    }

    private sealed class WaitingBackend : IAgentBackend
    {
        internal TaskCompletionSource Captured { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            var path = new ToolCall("path", "ViewImage", """{"path":"capture.png"}""");
            await sink.PublishAsync(new ToolStarted(path), cancellationToken);
            await sink.PublishAsync(new ToolCompleted(path.Id, "completed"), cancellationToken);
            var inline = new ToolCall("inline", "Screenshot", "{}");
            await sink.PublishAsync(new ToolStarted(inline), cancellationToken);
            var content = JsonSerializer.Serialize(new[] { new { type = "image", mimeType = "image/png", data = Png } });
            await sink.PublishAsync(new ToolCompleted(inline.Id, content), cancellationToken);
            Captured.SetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
