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
[DoNotParallelize]
public sealed class ChatAutoApprovalAdmissionTests
{
    [TestMethod]
    [DataRow((int)BackendKind.Claude, 0)]
    [DataRow((int)BackendKind.Codex, 0)]
    [DataRow((int)BackendKind.OpenAi, 0)]
    [DataRow((int)BackendKind.Claude, 1)]
    [DataRow((int)BackendKind.Codex, 1)]
    [DataRow((int)BackendKind.OpenAi, 1)]
    [DataRow((int)BackendKind.OpenAi, 2)]
    public async Task PendingRequestIsNotConvertedAndRevocationOrMalformedStoreFailsClosed(int provider, int malformed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await DialogTests.RunAsync(() => VerifyAsync((BackendKind)provider, malformed, timeout.Token), timeout.Token);
    }

    private static async Task<bool> VerifyAsync(BackendKind provider, int malformed, CancellationToken token)
    {
        using var folder = new TemporaryDirectory();
        using var http = new HttpClient();
        var processes = new DesktopProcessRunner();
        var configurationService = new ProjectConfigurations(folder.Path, new PreviewSecretStore(), new McpTransportFactory(processes, http));
        var profile = new BackendProfile(provider);
        var configuration = await configurationService.LoadAsync(folder.Path, token);
        var persistence = new ChatPersistence(folder.Path, new OperatingSystemSessionFileLocks());
        var saved = await persistence.CreateAsync(profile, token, (configuration.Skills, false, true));
        var access = await persistence.AcquireAsync(saved, token);
        var backend = new ApprovalBackend(provider);
        Func<BackendProfile, IAgentBackend> factory = _ => backend;
        await using var chat = new ProjectChat((folder.Path, saved, persistence), access, (factory, configurationService, configuration));
        var policy = (ChatAutoApprovalPolicy.ExistingRules, Guid.NewGuid());
        var verifying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        chat.ReadAutoApprovalPolicy = () => policy;
        chat.VerifyAutoApproval = async (expected, actual, admit, cancellation) =>
        {
            Assert.AreEqual(chat.Session.Id, expected.Id);
            Assert.AreEqual(policy, actual!.Value);
            if (++count == 2)
            {
                verifying.TrySetResult();
                await release.Task.WaitAsync(cancellation);
                if (malformed == 1)
                    throw new System.Text.Json.JsonException("Synthetic malformed workspace");
                if (malformed == 2)
                    throw new InvalidDataException("Synthetic null workspace");
            }
            await chat.EnsureWritableAsync(cancellation);
            return admit([], true);
        };

        try
        {
            Assert.IsTrue(chat.Start(new ChatSubmission("Preview only", profile, PermissionMode.Manual), token));
            await UntilAsync(() => chat.Approval?.Call.Id == "first", token);
            var pending = chat.Approval!;
            chat.ApplyAutoApproval(chat.Session, true, Guid.NewGuid());
            Assert.IsTrue(chat.AutoApproveEnabled);
            Assert.AreEqual(true, chat.Session.ChatAutoApproveAllOrdinary);
            Assert.AreSame(pending, chat.Approval);
            Assert.IsNull(pending.Decision);
            Assert.AreEqual(0, count);
            pending.Respond(new ApprovalDecision(true));

            var second = await backend.Second.Task.WaitAsync(token);
            Assert.IsTrue(second.Allowed);
            Assert.AreEqual(1, count);
            await verifying.Task.WaitAsync(token);
            // Cached rules are deliberately stale; the authoritative callback supplies none.
            chat.ReadAllowRules = () => provider == BackendKind.OpenAi
                ? [new ToolAllowRule("describe_session", null)] : [new ToolAllowRule("Bash", "synthetic fixture")];
            if (malformed == 0)
            {
                chat.SuspendAutoApproval();
                Assert.IsFalse(chat.AutoApproveEnabled);
            }
            release.TrySetResult();

            await UntilAsync(() => chat.Approval?.Call.Id == "third", token);
            Assert.IsNull(chat.Approval!.Decision);
            chat.Approval.Respond(new ApprovalDecision(false));
            Assert.IsFalse((await backend.Third.Task.WaitAsync(token)).Allowed);
            await UntilAsync(() => !chat.IsRunning, token);
            Assert.AreEqual(TurnStatus.Completed, chat.LastTurnStatus);
            return true;
        }
        finally
        {
            release.TrySetResult();
            chat.Approval?.Respond(new ApprovalDecision(false));
        }
    }

    private static async Task UntilAsync(Func<bool> condition, CancellationToken token)
    {
        while (!condition())
            await Task.Delay(10, token);
    }

    private sealed class ApprovalBackend(BackendKind provider) : IAgentBackend
    {
        internal TaskCompletionSource<ApprovalDecision> Second { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<ApprovalDecision> Third { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunTurnAsync(TurnRequest request, IAgentSink sink, CancellationToken cancellationToken)
        {
            foreach (var id in new[] { "first", "second", "third" })
            {
                var call = provider switch
                {
                    BackendKind.Claude => new ToolCall(id, "Bash", """{"command":"synthetic fixture"}"""),
                    BackendKind.Codex => new ToolCall(id, "Bash", """{"itemId":"fixture","command":"synthetic fixture"}"""),
                    _ => new ToolCall(id, "describe_session", "{}"),
                };
                await sink.PublishAsync(new ToolStarted(call), cancellationToken);
                var decision = await sink.RequestApprovalAsync(call, cancellationToken);
                if (id == "second") Second.TrySetResult(decision);
                if (id == "third") Third.TrySetResult(decision);
                await sink.PublishAsync(new ToolCompleted(id, "Synthetic", !decision.Allowed), cancellationToken);
            }
            await sink.PublishAsync(new TextDelta("Done"), cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
