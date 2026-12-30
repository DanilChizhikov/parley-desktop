using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;
using Newtonsoft.Json.Linq;
using Avalonia.Threading;
using Parley.Core;
using System.Net;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Relay;
using CoreDot = global::Parley.Core.PersonalDot;

namespace Parley.Desktop.Tests.PersonalDot;

[TestClass]
[DoNotParallelize]
public sealed class RelayWorkspaceTests
{
    [TestMethod]
    public async Task ReopeningUncertainDoesNotResendAndExactEventsAndArchiveStayDurable()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("dot-relay-");
        try
        {
            var relay = new FixtureRelay();
            relay.FailSend = true;
            using var service = new RelayWorkspaceService(Store(folder.FullName), relay);
            var state = await Connect(service, token);
            var row = await service.CreateConversationAsync("Fixture", token);
            var send = Request(state, row.Id);
            var error = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => service.SendAsync(send, token));
            Assert.AreEqual(CoreDot.DotRelayFailure.Uncertain, error.Failure);
            using var reopened = new RelayWorkspaceService(Store(folder.FullName), relay);
            var pending = await reopened.ReadAsync(token);
            Assert.AreEqual(DotDeliveryStatus.Uncertain, pending.Conversations.Single().Messages.Single().Delivery);
            var busy = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => reopened.SendAsync(Request(pending, row.Id), token));
            Assert.AreEqual(CoreDot.DotRelayFailure.Busy, busy.Failure);
            Assert.AreEqual(1, relay.Sends);
            var identity = relay.Last!;
            var root = Guid.NewGuid();
            var report = new CoreDot.DotTaskReport([new(root, null, "Reported root", CoreDot.DotTaskStatus.Running),
                new(Guid.NewGuid(), root, "Reported child", CoreDot.DotTaskStatus.Completed)]);
            relay.Events = [new CoreDot.DotEvent(identity, Guid.NewGuid(), 1) { Kind = CoreDot.DotEventKind.Report, Report = report },
                new CoreDot.DotEvent(identity, Guid.NewGuid(), 2) { Kind = CoreDot.DotEventKind.Progress, Text = "Actual progress" },
                new CoreDot.DotEvent(identity, Guid.NewGuid(), 3) { Kind = CoreDot.DotEventKind.Reply, Text = "Actual reply" }];
            var received = await reopened.PollConversationAsync(row.Id, token);
            var conversation = received.Conversations.Single();
            Assert.AreEqual(DotDeliveryStatus.ReplyReceived, conversation.Messages[0].Delivery);
            Assert.AreEqual(DotMessageRole.Progress, conversation.Messages[1].Role);
            Assert.AreEqual("Actual reply", conversation.Messages[2].Text);
            Assert.AreEqual("Reported root", conversation.LatestReport!.RootLabel);
            Assert.AreEqual("Reported root", conversation.LatestReport.Tasks.Single().ReportedParent);
            var archived = await reopened.ArchiveAsync(row.Id, token);
            Assert.IsFalse(archived.Conversations.Single().RelayCanArchive);
            Assert.AreEqual("Actual reply", archived.Conversations.Single().Messages[2].Text);
            using var store = Store(folder.FullName);
            var durable = (await store.ReadAllAsync(token)).Rows.Single();
            Assert.AreEqual(3L, durable.State!.ArchivedThrough);
            Assert.AreEqual(3L, durable.State.Cursor.Sequence);
            Assert.HasCount(3, durable.Archived);
            Assert.IsEmpty(durable.State.Events);
            var rowPath = Path.Combine(folder.FullName, "personal-dot-relay-v1", $"conversation-{row.Id:N}.json");
            var original = File.ReadAllText(rowPath);
            var corrupted = JObject.Parse(original);
            var reportNodes = (JArray)corrupted["Archived"]![0]!["Report"]!["Nodes"]!;
            reportNodes[0]!["ParentId"] = reportNodes[0]!["Id"]!.DeepClone();
            File.WriteAllText(rowPath, corrupted.ToString());
            await Assert.ThrowsExactlyAsync<InvalidDataException>(() => store.ReadAllAsync(token));
            corrupted = JObject.Parse(original);
            corrupted["Archived"]![2]!["Text"] = "Forged terminal";
            File.WriteAllText(rowPath, corrupted.ToString());
            await Assert.ThrowsExactlyAsync<InvalidDataException>(() => store.ReadAllAsync(token));
            File.WriteAllText(rowPath, original);
            Assert.AreEqual(1, relay.Sends);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task RotationWaitsExactInFlightLeaseAndOldConversationCannotAdoptNewConfiguration()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("dot-relay-rotation-");
        try
        {
            var relay = new FixtureRelay();
            using var store = Store(folder.FullName);
            using var service = new RelayWorkspaceService(store, relay);
            var state = await Connect(service, token);
            var first = await service.CreateConversationAsync("First", token);
            var other = await service.CreateConversationAsync("Second", token);
            var firstState = await store.CaptureAsync(first.Id, DotWorkspaceRules.DraftIdentity(state), token);
            var otherState = await store.CaptureAsync(other.Id, DotWorkspaceRules.DraftIdentity(state), token);
            var held = await store.OpenAsync(firstState.Scope, token);
            try
            {
                using var secondStore = Store(folder.FullName);
                await using (var independent = await secondStore.OpenAsync(otherState.Scope, token))
                    Assert.AreEqual(otherState.Scope, (await independent.ReadAsync(token)).Scope);
                var replacement = secondStore.ChangeConfigurationAsync((prior, _) => Task.FromResult(prior with
                    { Revision = Guid.NewGuid(), Reference = "new-fixture-ref" }), token);
                await Task.Delay(120, token);
                Assert.IsFalse(replacement.IsCompleted);
                Assert.AreEqual(firstState.Scope, (await held.ReadAsync(token)).Scope);
                await held.DisposeAsync();
                await replacement;
                var current = await service.ReadAsync(token);
                Assert.IsTrue(current.Conversations.All(item => item.RelayReadOnly));
                var stale = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => service.SendAsync(Request(current, first.Id), token));
                Assert.AreEqual(CoreDot.DotRelayFailure.AuthorityLost, stale.Failure);
                Assert.AreEqual(0, relay.Sends);
                var staleConfig = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => store.ReadAllAsync(token, state.ConnectionRevision));
                Assert.AreEqual(CoreDot.DotRelayFailure.AuthorityLost, staleConfig.Failure);
                var reads = relay.Reads;
                Assert.IsFalse((await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(state), token)).Connected);
                Assert.AreEqual(reads, relay.Reads);
            }
            finally { await held.DisposeAsync(); }
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task ActualComposerPollsAcceptedReplyBeforeOldTimerAndStopsAfterReply()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(async () =>
        {
            var token = deadline.Token;
            var folder = Directory.CreateTempSubdirectory("dot-relay-poll-ui-");
            var relay = new FixtureRelay { ReplyOnSecondSubmissionRead = true };
            var service = new RelayWorkspaceService(Store(folder.FullName), relay);
            await Connect(service, token);
            var row = await service.CreateConversationAsync("Fixture", token);
            await using var dot = new DotWorkspaceView(service, new PreviewSecretStore(), () => []);
            var window = new Window { Width = 850, Height = 650, Content = dot.Main };
            try
            {
                window.Show(); dot.Start();
                while (dot.Conversations.Count == 0) await Task.Delay(10, token);
                dot.Select(row.Id);
                var prompt = dot.Main.GetVisualDescendants().OfType<TextBox>().Single(input => input.Classes.Contains("dot-composer-input"));
                Assert.IsTrue(prompt.Focus());
                window.KeyTextInput("Synthetic live prompt");
                var send = dot.Main.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == DotUi.Text("Send"));
                Assert.IsTrue(send.IsEffectivelyEnabled);
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                using var replyDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                replyDeadline.CancelAfter(TimeSpan.FromSeconds(7));
                while (dot.Conversations.Single(item => item.Id == row.Id).Messages.All(message => message.Role != DotMessageRole.Dot))
                    await Task.Delay(10, replyDeadline.Token);
                Assert.AreEqual("Synthetic fast reply", dot.Conversations.Single(item => item.Id == row.Id).Messages.Last().Text);
                Assert.AreEqual(1, relay.Sends);
                Assert.AreEqual(2, relay.SubmissionReads);
                await Task.Delay(TimeSpan.FromSeconds(2), token);
                Assert.AreEqual(2, relay.SubmissionReads);
                return true;
            }
            finally
            {
                window.Close();
                await dot.DisposeAsync();
                folder.Delete(true);
            }
        }, deadline.Token);
    }

    [TestMethod]
    public async Task ActualComposerEnterAndClickUseSameGuardAndNoMailOrAttachmentAction()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var token = deadline.Token;
            var folder = Directory.CreateTempSubdirectory("dot-relay-ui-");
            var relay = new FixtureRelay();
            var service = new RelayWorkspaceService(Store(folder.FullName), relay);
            await Connect(service, token);
            var created = await service.CreateConversationAsync("Fixture", token);
            var other = await service.CreateConversationAsync("Other", token);
            await using var dot = new DotWorkspaceView(service, new PreviewSecretStore(), () => []);
            var window = new Window { Width = 850, Height = 650, Content = dot.Main };
            try
            {
                window.Show(); dot.Start();
                while (dot.Conversations.Count < 2) await Task.Delay(10, token);
                dot.Select(created.Id);
                window.UpdateLayout();
                var prompt = dot.Main.GetVisualDescendants().OfType<TextBox>().Single(input => input.Classes.Contains("dot-composer-input"));
                var send = dot.Main.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == DotUi.Text("Send"));
                Assert.IsTrue(prompt.Focus());
                window.KeyTextInput("Synthetic exact prompt");
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
                Assert.AreEqual(0, relay.Sends);
                window.KeyTextInput("second line");
                Assert.IsTrue(prompt.Text!.Contains('\n'));
                var exactPrompt = prompt.Text;
                Assert.IsTrue(send.IsEffectivelyEnabled);
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                while (dot.Conversations.Single(item => item.Id == created.Id).Messages.Count == 0 || !prompt.IsEffectivelyEnabled)
                    await Task.Delay(10, token);
                Assert.AreEqual(1, relay.Sends);
                Assert.AreEqual(exactPrompt, dot.Conversations.Single(item => item.Id == created.Id).Messages.Single().Text);
                Assert.IsTrue(string.IsNullOrEmpty(prompt.Text));
                window.KeyTextInput("Do not resend");
                Assert.IsFalse(send.IsEffectivelyEnabled);
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.AreEqual(1, relay.Sends);
                var context = dot.Main.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button) == DotUi.Text("ContextToShare")).ToArray();
                Assert.IsTrue(context.Length > 0 && context.All(button => !button.IsEffectivelyEnabled));
                dot.Select(other.Id);
                prompt.Focus();
                window.KeyTextInput("Second conversation");
                Assert.IsTrue(send.IsEffectivelyEnabled);
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (dot.Conversations.Single(item => item.Id == other.Id).Messages.Count == 0) await Task.Delay(10, token);
                Assert.AreEqual(2, relay.Sends);
                return true;
            }
            finally
            {
                await dot.DisposeAsync();
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                folder.Delete(true);
            }
        }, deadline.Token);
    }

    [TestMethod]
    public async Task IsolatedRelayDirectoryAndFileLinksCannotReachOutsideOwnedProfile()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Inconclusive("Isolated live profiles are macOS only."); return; }
        var folder = Directory.CreateTempSubdirectory("relay-path-");
        var outside = Directory.CreateTempSubdirectory("relay-outside-");
        var child = Path.Combine(folder.FullName, "personal-dot-relay-v1");
        var moved = child + "-original";
        var sentinel = Path.Combine(outside.FullName, "configuration.json");
        File.WriteAllText(sentinel, "unchanged");
        var token = CancellationToken.None;
        try
        {
            using var store = Store(folder.FullName);
            await store.ReadAllAsync(token);
            var config = Path.Combine(child, "configuration.json");
            File.CreateSymbolicLink(config, sentinel);
            await Assert.ThrowsExactlyAsync<IOException>(() => store.ReadAllAsync(token));
            File.Delete(config);
            var lockFile = Path.Combine(child, "configuration.lock");
            File.Delete(lockFile);
            File.CreateSymbolicLink(lockFile, sentinel);
            await Assert.ThrowsExactlyAsync<IOException>(() => store.ReadAllAsync(token));
            File.Delete(lockFile);
            Directory.Move(child, moved);
            Directory.CreateSymbolicLink(child, outside.FullName);
            await Assert.ThrowsExactlyAsync<IOException>(() => store.CreateAsync("Rejected", token));
            Assert.AreEqual("unchanged", File.ReadAllText(sentinel));
            Assert.HasCount(1, Directory.GetFileSystemEntries(outside.FullName));
            Directory.Delete(child);
            Directory.Move(moved, child);
        }
        finally { folder.Delete(true); outside.Delete(true); }
    }

    [TestMethod]
    public async Task CredentialClearsImmediatelyOnEndpointOrMethodEditAndStaleStatusClears()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(async () =>
        {
            var view = new RelayConnectionView();
            var window = new Window { Width = 850, Height = 650, Content = view };
            try
            {
                window.Show(); window.UpdateLayout();
                var endpoint = view.GetVisualDescendants().OfType<TextBox>().Single(control => AutomationProperties.GetName(control) == DotUi.Text("RelayEndpoint"));
                var token = view.GetVisualDescendants().OfType<TextBox>().Single(control => AutomationProperties.GetName(control) == DotUi.Text("RelayCredential"));
                var method = view.GetVisualDescendants().OfType<ComboBox>().Single();
                var save = view.GetVisualDescendants().OfType<Button>().Single(control => AutomationProperties.GetName(control) == DotUi.Text("SaveAndTestConnection"));
                var captures = new List<(DotConnectionSettings Settings, string Credential)>();
                view.SaveRequested += (settings, credential) => captures.Add((settings, credential));
                endpoint.Text = "https://first.invalid/v1/"; token.Text = "old-fixture";
                Assert.IsTrue(save.IsEnabled);
                endpoint.Text = "https://second.invalid/v1/";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsEmpty(captures); Assert.IsTrue(string.IsNullOrEmpty(token.Text));
                token.Text = "another-fixture";
                method.SelectedIndex = 1;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsEmpty(captures); Assert.IsTrue(string.IsNullOrEmpty(token.Text));
                token.Text = "current-fixture";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.HasCount(1, captures);
                Assert.AreEqual("https://second.invalid/v1/", captures[0].Settings.RelayEndpoint);
                Assert.IsTrue(captures[0].Settings.RelaySiteAuthorization);
                Assert.AreEqual("current-fixture", captures[0].Credential);
                Assert.IsTrue(string.IsNullOrEmpty(token.Text));
                var first = new DotWorkspaceState { Settings = captures[0].Settings, ConnectionRevision = Guid.NewGuid(), ConnectionVerified = true };
                view.Show(first, false); view.Status(DotUi.Text("RelayReachable"));
                endpoint.Text = "https://third.invalid/v1/";
                Assert.IsFalse(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == DotUi.Text("RelayReachable")));
                view.Show(first, false); view.Status(DotUi.Text("RelayReachable"));
                method.SelectedIndex = 0;
                Assert.IsFalse(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == DotUi.Text("RelayReachable")));
                view.Show(first, false); view.Status(DotUi.Text("RelayReachable"));
                view.Show(first with { ConnectionRevision = Guid.NewGuid(), ConnectionVerified = false }, true);
                Assert.IsFalse(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == DotUi.Text("RelayReachable")));
                return true;
            }
            finally
            {
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult(); window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }, deadline.Token);
    }

    [TestMethod]
    public async Task RelayReadDoesNotBlockActualDispatcherDuringStorageGuard()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("relay-ui-read-");
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var store = new RelayWorkspaceStore(folder.FullName, new OperatingSystemSessionFileLocks(), () =>
            { entered.TrySetResult(); release.Wait(deadline.Token); });
            using var service = new RelayWorkspaceService(store, new FixtureRelay());
            Task<DotWorkspaceState>? read = null;
            try
            {
                read = service.ReadAsync(deadline.Token);
                await entered.Task.WaitAsync(deadline.Token);
                Assert.IsTrue(Dispatcher.UIThread.CheckAccess());
                Assert.IsFalse(read.IsCompleted);
                release.Set();
                Assert.IsEmpty((await read).Conversations);
                return true;
            }
            finally { release.Set(); if (read != null) await read; folder.Delete(true); }
        }, deadline.Token);
    }

    [TestMethod]
    public async Task StdinProvisionRefusesNormalNonemptyAndInvalidCredentialWithoutRelayStorage()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Inconclusive("Isolated live profiles are macOS only."); return; }
        var folder = Directory.CreateTempSubdirectory("relay-enroll-");
        try
        {
            var marker = Path.Combine(folder.FullName, LiveTestProfile.MarkerName);
            File.WriteAllText(marker, LiveTestProfile.MarkerPrefix + Guid.NewGuid().ToString("N") + "\n");
            File.SetUnixFileMode(marker, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var profile = LiveTestProfile.Open(folder.FullName);
            string[] args = [LiveTestProfile.Argument, folder.FullName, RelayLiveTestConnect.Option, "https://relay.invalid/v1/"];
            Assert.ThrowsExactly<ArgumentException>(() => RelayLiveTestConnect.RequireArguments(args, null, true));
            Assert.ThrowsExactly<ArgumentException>(() => RelayLiveTestConnect.RequireArguments(args, profile, false));
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => RelayLiveTestConnect.RunAsync(args, profile, true, new StringReader("bad\ncredential"), CancellationToken.None));
            Assert.IsFalse(Directory.Exists(Path.Combine(folder.FullName, "personal-dot-relay-v1")));
            File.WriteAllText(Path.Combine(folder.FullName, "existing.txt"), "untouched");
            Assert.ThrowsExactly<IOException>(() => RelayLiveTestConnect.RequireArguments(args, profile, true));
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task ReplacedConversationLockDuringSecretLookupRefusesActualWireAndRetainsUncertain()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Inconclusive("Exact Darwin live profile authority."); return; }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("relay-wire-lease-");
        var secrets = new BlockingSecrets();
        using var handler = new SyntheticHttpsHandler();
        using var store = Store(folder.FullName);
        using var service = RelayWorkspaceService.CreateLive(store, secrets, handler);
        Task<DotWorkspaceState>? pending = null;
        string? moved = null;
        string? lockPath = null;
        try
        {
            var saved = await service.SaveSettingsAsync(new() { Enabled = true, RelayEndpoint = "https://relay.invalid/v1/",
                CredentialReference = "fixture-credential", RelaySiteAuthorization = true }, _ => Task.CompletedTask, token);
            Assert.IsTrue((await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token)).Connected);
            Assert.AreEqual(1, handler.Reads);
            var connected = await service.ReadAsync(token);
            var conversation = await service.CreateConversationAsync("Fixture", token);
            secrets.Block = true;
            pending = service.SendAsync(Request(connected, conversation.Id), token);
            await secrets.Entered.Task.WaitAsync(token);
            lockPath = Path.Combine(folder.FullName, "personal-dot-relay-v1", $"conversation-{conversation.Id:N}.lock");
            moved = lockPath + ".original";
            File.Move(lockPath, moved);
            using (var replacement = new FileStream(lockPath, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) { }
            secrets.Release.TrySetResult();
            var refused = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => pending);
            Assert.AreEqual(CoreDot.DotRelayFailure.Uncertain, refused.Failure);
            Assert.AreEqual(0, handler.Writes);
            File.Delete(lockPath); File.Move(moved, lockPath); moved = null;
            var after = await service.ReadAsync(token);
            Assert.AreEqual(DotDeliveryStatus.Uncertain, after.Conversations.Single().Messages.Single().Delivery);
        }
        finally
        {
            secrets.Release.TrySetResult();
            if (pending != null) try { await pending; } catch (CoreDot.DotRelayException) { }
            if (moved != null && lockPath != null && File.Exists(moved)) { File.Delete(lockPath); File.Move(moved, lockPath); }
            service.Dispose();
            folder.Delete(true);
        }
    }

    [TestMethod]
    public async Task LostConfigurationLeaseAfterBlockedVaultCannotPublishOldVerificationOverReplacement()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Inconclusive("Exact Darwin live profile authority."); return; }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("relay-config-lease-");
        var secrets = new BlockingSecrets();
        using var handler = new SyntheticHttpsHandler();
        using var store = Store(folder.FullName);
        using var replacementStore = Store(folder.FullName);
        using var service = RelayWorkspaceService.CreateLive(store, secrets, handler);
        Task<DotConnectionResult>? pending = null;
        string? moved = null;
        string? lockPath = null;
        try
        {
            var saved = await service.SaveSettingsAsync(new() { Enabled = true, RelayEndpoint = "https://relay.invalid/v1/",
                CredentialReference = "fixture-credential", RelaySiteAuthorization = true }, _ => Task.CompletedTask, token);
            Assert.IsTrue((await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token)).Connected);
            var connected = await service.ReadAsync(token);
            secrets.Block = true;
            pending = service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(connected), token);
            await secrets.Entered.Task.WaitAsync(token);
            lockPath = Path.Combine(folder.FullName, "personal-dot-relay-v1", "configuration.lock");
            moved = lockPath + ".original";
            File.Move(lockPath, moved);
            using (var replacement = new FileStream(lockPath, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) { }
            var updated = await replacementStore.ChangeConfigurationAsync((prior, _) => Task.FromResult(prior with
                { Revision = Guid.NewGuid(), Reference = "replacement-credential", Verified = true }), token);
            secrets.Release.TrySetResult();
            var refused = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => pending);
            Assert.AreEqual(CoreDot.DotRelayFailure.AuthorityLost, refused.Failure);
            Assert.AreEqual(1, handler.Reads);
            Assert.AreEqual(0, handler.Writes);
            var after = await replacementStore.ReadConfigurationAsync(token);
            Assert.AreEqual(updated, after);
            Assert.IsTrue(after.Verified);
            File.Delete(lockPath); File.Move(moved, lockPath); moved = null;
        }
        finally
        {
            secrets.Release.TrySetResult();
            if (pending != null) try { await pending; } catch (CoreDot.DotRelayException) { }
            if (moved != null && lockPath != null && File.Exists(moved)) { File.Delete(lockPath); File.Move(moved, lockPath); }
            service.Dispose(); replacementStore.Dispose();
            folder.Delete(true);
        }
    }

    private sealed class BlockingSecrets : ISecretStore
    {
        internal bool Block;
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<string?> GetAsync(string key, CancellationToken token)
        {
            Assert.AreEqual("fixture-credential", key);
            if (Block) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); }
            return "fixture-synthetic-token";
        }
        public ValueTask SetAsync(string key, string value, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DeleteAsync(string key, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class SyntheticHttpsHandler : HttpMessageHandler
    {
        internal int Reads;
        internal int Writes;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.IsFalse(request.Headers.Contains("Authorization"));
            Assert.AreEqual("Bearer fixture-synthetic-token", request.Headers.GetValues("OAI-Sites-Authorization").Single());
            var input = JObject.Parse(await request.Content!.ReadAsStringAsync(token));
            JObject result;
            if (request.RequestUri!.AbsolutePath.EndsWith("/events/read", StringComparison.Ordinal))
            {
                Reads++;
                result = new JObject { ["version"] = 1, ["scope"] = input["scope"]!.DeepClone(), ["after"] = input["after"]!.DeepClone(), ["events"] = new JArray() };
            }
            else
            {
                Writes++;
                result = new JObject { ["version"] = 1, ["identity"] = input["identity"]!.DeepClone(), ["receiptId"] = Guid.NewGuid().ToString("D") };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(result.ToString(), Encoding.UTF8, "application/json") };
        }
    }

    private static RelayWorkspaceStore Store(string path) => new(path, new OperatingSystemSessionFileLocks());
    private static DotSendRequest Request(DotWorkspaceState state, Guid id) => new()
    { ConversationId = id, RequestId = Guid.NewGuid(), Text = "Synthetic prompt", ExpectedSettingsIdentity = DotWorkspaceRules.DraftIdentity(state) };
    private static async Task<DotWorkspaceState> Connect(RelayWorkspaceService service, CancellationToken token)
    {
        var saved = await service.SaveSettingsAsync(new() { RelayEndpoint = "https://relay.invalid/v1/", CredentialReference = "fixture-ref", Enabled = true }, _ => Task.CompletedTask, token);
        Assert.IsFalse(saved.ConnectionVerified);
        Assert.IsTrue((await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token)).Connected);
        return await service.ReadAsync(token);
    }

    private sealed class FixtureRelay : CoreDot.IDotRelayTransport
    {
        internal bool FailSend;
        internal bool ReplyOnSecondSubmissionRead;
        internal int SubmissionReads;
        internal int Sends;
        internal int Reads;
        internal CoreDot.DotIdentity? Last;
        internal IReadOnlyList<CoreDot.DotEvent> Events = [];
        public ValueTask<CoreDot.DotDeliveryReceipt> EnqueueAsync(CoreDot.DotSubmission submission, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Sends++;
            var identity = submission.Request.Identity;
            Last = identity;
            if (FailSend) throw new IOException("Synthetic send failure.");
            return ValueTask.FromResult(new CoreDot.DotDeliveryReceipt(identity, Guid.NewGuid()));
        }
        public ValueTask<CoreDot.DotEventPage> ReadEventsAsync(CoreDot.DotPoll poll, CancellationToken token)
        {
            Reads++;
            if (ReplyOnSecondSubmissionRead && Last is { } identity && identity.Scope == poll.Cursor.Scope && ++SubmissionReads == 2)
                Events = [new CoreDot.DotEvent(identity, Guid.NewGuid(), 1) { Kind = CoreDot.DotEventKind.Reply, Text = "Synthetic fast reply" }];
            return ValueTask.FromResult(new CoreDot.DotEventPage(poll.Cursor, Events.Where(item => item.Identity.Scope == poll.Cursor.Scope && item.Sequence > poll.Cursor.Sequence).ToArray()));
        }
    }
}
