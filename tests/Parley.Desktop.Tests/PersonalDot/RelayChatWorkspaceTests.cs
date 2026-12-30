using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Relay;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using CoreDot = global::Parley.Core.PersonalDot;

namespace Parley.Desktop.Tests.PersonalDot;

[TestClass]
[DoNotParallelize]
public sealed class RelayChatWorkspaceTests
{
    [TestMethod]
    public async Task PermanentRowIsUniqueAcrossStoresAndCannotBeRemovedOrRenamed()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("dot-permanent-");
        var other = Directory.CreateTempSubdirectory("dot-permanent-other-");
        try
        {
            using var first = Store(folder.FullName);
            using var second = Store(folder.FullName);
            await Task.WhenAll(first.EnsurePermanentAsync(token), second.EnsurePermanentAsync(token));
            var main = (await first.ReadAllAsync(token)).Rows.Single();
            Assert.IsTrue(main.IsPermanent);
            await second.EnsurePermanentAsync(token);
            Assert.AreEqual(main.Id, (await second.ReadAllAsync(token)).Rows.Single().Id);
            var invalidDelete = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => first.DeleteAsync(main.Id, token));
            Assert.AreEqual(CoreDot.DotRelayFailure.InvalidInput, invalidDelete.Failure);
            var invalidRename = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => second.RenameAsync(main.Id, "Renamed", token));
            Assert.AreEqual(CoreDot.DotRelayFailure.InvalidInput, invalidRename.Failure);
            var ordinary = await first.CreateAsync(main.Title, token);
            Assert.IsFalse(ordinary.IsPermanent);
            await first.DeleteAsync(ordinary.Id, token);
            Assert.AreEqual(main.Id, (await second.ReadAllAsync(token)).Rows.Single().Id);
            using var separate = Store(other.FullName);
            await separate.EnsurePermanentAsync(token);
            Assert.AreNotEqual(main.Id, (await separate.ReadAllAsync(token)).Rows.Single().Id);
        }
        finally { folder.Delete(true); other.Delete(true); }
    }

    [TestMethod]
    public async Task DeleteWaitsForInFlightSendRefusesAcceptedAndUncertainAndKeepsOtherHistory()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var folder = Directory.CreateTempSubdirectory("dot-delete-owned-");
        var relay = new Relay();
        try
        {
            using var first = Store(folder.FullName);
            using var second = Store(folder.FullName);
            using var service = new RelayWorkspaceService(first, relay);
            var connected = await Connect(service, token);
            var active = await service.CreateConversationAsync("Active", token);
            var untouched = await service.CreateConversationAsync("Untouched", token);
            var permanent = (await service.EnsurePermanentAsync(token)).Conversations.Single(item => item.IsPermanent);
            relay.Block = true;
            var send = service.SendAsync(Request(connected, active.Id), token);
            try
            {
                await relay.Entered.Task.WaitAsync(token);
                var deletion = Task.Run(() => second.DeleteAsync(active.Id, token), token);
                await Task.Delay(100, token);
                Assert.IsFalse(deletion.IsCompleted);
                relay.Release.TrySetResult();
                await send;
                var busy = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => deletion);
                Assert.AreEqual(CoreDot.DotRelayFailure.Busy, busy.Failure);
                var pending = (await service.ReadAsync(token)).Conversations.Single(item => item.Id == active.Id);
                Assert.AreEqual(DotDeliveryStatus.Accepted, pending.Messages.Single().Delivery);
            }
            finally { relay.Release.TrySetResult(); }
            relay.Reply = true;
            await service.PollConversationAsync(active.Id, token);
            var retained = (await service.ReadAsync(token)).Conversations.Single(item => item.Id == active.Id);
            Assert.AreEqual("Synthetic reply", retained.Messages.Last().Text);
            await service.DeleteConversationAsync(active.Id, token);
            var missing = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => first.CaptureAsync(active.Id, DotWorkspaceRules.DraftIdentity(connected), token));
            Assert.AreEqual(CoreDot.DotRelayFailure.AuthorityLost, missing.Failure);
            var uncertain = await service.CreateConversationAsync("Uncertain", token);
            relay.Fail = true;
            await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => service.SendAsync(Request(connected, uncertain.Id), token));
            var rejected = await Assert.ThrowsExactlyAsync<CoreDot.DotRelayException>(() => second.DeleteAsync(uncertain.Id, token));
            Assert.AreEqual(CoreDot.DotRelayFailure.Busy, rejected.Failure);
            var rows = (await second.ReadAllAsync(token)).Rows;
            CollectionAssert.AreEquivalent(new[] { untouched.Id, permanent.Id, uncertain.Id }, rows.Select(item => item.Id).ToArray());
            Assert.AreEqual(2, relay.Sends);
            Assert.AreEqual(CoreDot.DotDeliveryState.Uncertain, rows.Single(item => item.Id == uncertain.Id).State!.Current!.State);
            Assert.IsFalse(File.Exists(Path.Combine(folder.FullName, "personal-dot-relay-v1", $"conversation-{active.Id:N}.json")));
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task OrdinaryTranscriptIsSimpleAndDeleteConfirmationDoesNotRemovePinnedOrCancelledChat()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(async () =>
        {
            var token = deadline.Token;
            var folder = Directory.CreateTempSubdirectory("dot-simple-chat-ui-");
            var relay = new Relay { Reply = true };
            var service = new RelayWorkspaceService(Store(folder.FullName), relay);
            var connected = await Connect(service, token);
            var history = await service.CreateConversationAsync("Ordinary", token);
            await service.SendAsync(Request(connected, history.Id), token);
            await service.PollConversationAsync(history.Id, token);
            await using var dot = new DotWorkspaceView(service, new PreviewSecretStore(), () => []);
            // The preview window owns its directory and removes it on close. Keep relay fixture data separate.
            var previewFolder = Directory.CreateTempSubdirectory("dot-simple-chat-window-");
            var window = new MainWindow(previewFolder.FullName, preview: true) { StartScreen = "empty", Width = 1080, Height = 700 };
            var dialogs = window.FindControl<DialogHost>("Dialogs")!;
            var shell = window.FindControl<Grid>("ShellGrid")!;
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("250,*"), Children = { dot.Sidebar, dot.Main } };
            Grid.SetColumn(dot.Main, 1);
            Grid.SetRow(layout, 1); Grid.SetColumn(layout, 1); Grid.SetColumnSpan(layout, 2);
            try
            {
                window.Show();
                shell.Children.Add(layout);
                dot.Start();
                while (dot.Conversations.Count < 2) await Task.Delay(10, token);
                var main = dot.Conversations.Single(item => item.IsPermanent);
                dot.Select(history.Id);
                window.UpdateLayout();
                Assert.IsFalse(dot.Main.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == DotUi.Text("ExternalTask")));
                Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<SelectableTextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == "Synthetic reply"));
                Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == DotUi.Text("DeliveryReplyReceived")));
                var sidebarButtons = dot.Sidebar.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToArray();
                var pinIndex = Array.FindIndex(sidebarButtons, button => AutomationProperties.GetName(button) == main.Title);
                var ordinaryIndex = Array.FindIndex(sidebarButtons, button => AutomationProperties.GetName(button) == history.Title);
                Assert.IsTrue(pinIndex >= 0 && ordinaryIndex > pinIndex);
                Button DeleteButton() => dot.Sidebar.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == DotUi.Text("DeleteConversation"));
                Button Confirm(string text) => dialogs.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));
                DeleteButton().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Assert.IsTrue(dialogs.IsOpen);
                Assert.IsTrue(dialogs.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == UiText.Format("DotDeleteConversationWarning", history.Title)));
                Confirm(UiText.Get("CancelAction")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (!DeleteButton().IsEffectivelyEnabled) await Task.Delay(10, token);
                Assert.AreEqual(2, dot.Conversations.Count);
                DeleteButton().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Confirm(DotUi.Text("DeleteConversation")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                while (dot.Conversations.Count != 1) await Task.Delay(10, token);
                Assert.AreEqual(main.Id, dot.Conversations.Single().Id);
                Assert.IsFalse(dot.Sidebar.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == DotUi.Text("DeleteConversation")));
                window.UpdateLayout();
                Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text == DotUi.Text("PinnedHistoryHelp")));
                Assert.IsTrue(dot.Main.GetVisualDescendants().OfType<Button>().Any(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == DotUi.Text("OpenChatGPT")));
                return true;
            }
            finally
            {
                while (dialogs.IsOpen) dialogs.Dismiss();
                await dot.DisposeAsync();
                shell.Children.Remove(layout);
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (Directory.Exists(previewFolder.FullName)) previewFolder.Delete(true);
                folder.Delete(true);
            }
        }, deadline.Token);
    }

    [TestMethod]
    public Task LocalBubbleTracksSelectionAndOnlyFirstReadReplyEndsTheWait() =>
        RunChatAsync(async (chat, relay, token) =>
        {
            relay.Block = true;
            relay.Reply = true;
            relay.BlockRead = true;
            var other = chat.View.Conversations.Single(item => !item.IsPermanent);
            chat.Send(enter: true);
            chat.AssertWaiting(DotUi.Text("Sending"));
            Assert.AreEqual(1, chat.PromptBubbles);
            Assert.AreEqual(0, chat.Pinned.Messages.Count);
            await relay.Entered.Task.WaitAsync(token);
            chat.View.Select(other.Id);
            chat.AssertStopped();
            Assert.AreEqual(0, chat.PromptBubbles);
            Assert.IsTrue(chat.Prompt.Focus());
            chat.Window.KeyTextInput("Other draft");
            chat.View.Select(chat.Pinned.Id);
            chat.AssertWaiting(DotUi.Text("Sending"));
            Assert.IsTrue(string.IsNullOrEmpty(chat.Prompt.Text));
            relay.Release.TrySetResult();
            await relay.Reading.Task.WaitAsync(token);
            Assert.AreEqual(DotDeliveryStatus.Accepted, chat.Pinned.Messages.Single().Delivery);
            Assert.AreEqual(1, chat.PromptBubbles);
            chat.AssertWaiting(Accepted);
            chat.Click("Tasks");
            chat.AssertStopped();
            chat.Click("Chat");
            chat.AssertWaiting(Accepted);
            chat.View.Main.IsVisible = false;
            chat.AssertStopped();
            chat.View.Main.IsVisible = true;
            chat.AssertWaiting(Accepted);
            relay.ReleaseRead.TrySetResult();
            await chat.UntilAsync(() => chat.CountText("Synthetic reply") == 1);
            chat.AssertStopped();
            Assert.AreEqual(1, relay.Sends);
            Assert.AreEqual(1, relay.SubmissionReads);
            chat.View.Select(other.Id);
            Assert.AreEqual("Other draft", chat.Prompt.Text);
        });

    [TestMethod]
    public Task ImmediateReplyInNewOrdinaryChatReplacesLocalBubbleOnce() =>
        RunChatAsync(async (chat, relay, _) =>
        {
            var ordinary = chat.View.Conversations.Single(item => !item.IsPermanent);
            chat.View.Select(ordinary.Id);
            relay.Reply = true;
            chat.Send();
            await chat.UntilAsync(() => chat.CountText("Synthetic reply") == 1);
            var updated = chat.View.Conversations.Single(item => item.Id == ordinary.Id);
            Assert.AreEqual("Synthetic prompt", updated.Title);
            Assert.AreEqual(2, updated.Messages.Count);
            Assert.AreEqual(1, chat.PromptBubbles);
            Assert.AreEqual(1, chat.CountText(DotUi.Text("DeliveryReplyReceived")));
            Assert.AreEqual(1, relay.Sends);
            Assert.AreEqual(1, relay.SubmissionReads);
            chat.AssertStopped();
        });

    [TestMethod]
    public Task AcceptedRestoresWithoutResendAndReadFailureSuspendsAnimation() =>
        RunChatAsync(async (chat, relay, token) =>
        {
            relay.BlockRead = true;
            chat.Send();
            await relay.Reading.Task.WaitAsync(token);
            chat.AssertWaiting(Accepted);
            await chat.View.DisposeAsync();
            chat.AssertStopped();
            relay.FailRead = true;
            await chat.ReopenAsync();
            chat.AssertWaiting(Accepted);
            relay.ReleaseRead.TrySetResult();
            await chat.UntilAsync(() => chat.CountText(DotUi.Text("RelayAcceptedOnly")) == 1);
            chat.AssertStopped();
            Assert.AreEqual(DotDeliveryStatus.Accepted, chat.Pinned.Messages.Single().Delivery);
            relay.FailRead = false;
            relay.Reply = true;
            chat.View.Select(chat.View.Conversations.Single(item => !item.IsPermanent).Id);
            chat.View.Select(chat.Pinned.Id);
            await chat.UntilAsync(() => chat.CountText("Synthetic reply") == 1);
            chat.AssertStopped();
            Assert.AreEqual(1, relay.Sends);
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task FailedOrCancelledSendRestoresUncertaintyWithoutAnimation(bool cancel) =>
        RunChatAsync(async (chat, relay, token) =>
        {
            relay.Block = true;
            relay.Fail = !cancel;
            chat.Send();
            await relay.Entered.Task.WaitAsync(token);
            chat.AssertWaiting(DotUi.Text("Sending"));
            if (!cancel)
            {
                relay.Release.TrySetResult();
                await chat.UntilAsync(() => chat.CountText(DotUi.Text("DeliveryUncertain")) == 1);
                chat.AssertStopped();
                Assert.IsTrue(string.IsNullOrEmpty(chat.Prompt.Text));
            }
            await chat.View.DisposeAsync();
            chat.AssertStopped();
            await chat.ReopenAsync();
            Assert.AreEqual(DotDeliveryStatus.Uncertain, chat.Pinned.Messages.Single().Delivery);
            Assert.AreEqual(1, chat.CountText(DotUi.Text("DeliveryUncertain")));
            chat.AssertStopped();
            chat.Click("Send");
            Assert.AreEqual(1, relay.Sends);
        });

    [TestMethod]
    public Task RejectedBeforeCaptureRestoresDraftWithoutPhantomHistory() =>
        RunChatAsync(async (chat, relay, token) =>
        {
            using var other = new RelayWorkspaceService(Store(chat.Path), relay);
            await other.DisconnectAsync(token);
            chat.Send();
            await chat.UntilAsync(() => chat.CountText(DotUi.Text("OperationFailed")) == 1);
            chat.AssertStopped();
            Assert.AreEqual(0, chat.PromptBubbles);
            Assert.AreEqual("Synthetic prompt", chat.Prompt.Text);
            Assert.AreEqual(0, chat.Pinned.Messages.Count);
            Assert.AreEqual(0, relay.Sends);
        });

    private static string Accepted => DotUi.Text("RelayAcceptedOnly") + " · " + DotUi.Text("AwaitingReply");

    private static async Task RunChatAsync(Func<Chat, Relay, CancellationToken, Task> test)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        await DialogTests.RunAsync(async () =>
        {
            var folder = Directory.CreateTempSubdirectory("dot-wait-");
            var relay = new Relay();
            var chat = new Chat(folder.FullName, relay, token);
            try
            {
                using (var setup = new RelayWorkspaceService(Store(folder.FullName), relay))
                {
                    await Connect(setup, token);
                    await setup.CreateConversationAsync(DotUi.Text("NewConversationTitle"), token);
                }
                chat.Window.Show();
                await chat.ReopenAsync();
                await test(chat, relay, token);
                return true;
            }
            finally
            {
                if (chat.View != null) await chat.View.DisposeAsync();
                chat.Window.Close();
                folder.Delete(true);
            }
        }, token);
    }

    private sealed class Chat(string path, Relay relay, CancellationToken token)
    {
        internal string Path { get; } = path;
        internal Window Window { get; } = new() { Width = 760, Height = 580 };
        internal DotWorkspaceView View { get; private set; } = null!;
        internal DotConversation Pinned => View.Conversations.Single(item => item.IsPermanent);
        private IEnumerable<Visual> Controls => View.Main.GetVisualDescendants();
        internal TextBox Prompt => Controls.OfType<TextBox>().Single(input => input.Classes.Contains("dot-composer-input"));
        internal int PromptBubbles => Controls.OfType<SelectableTextBlock>().Count(item => item.IsEffectivelyVisible && item.Text == "Synthetic prompt");

        internal async Task ReopenAsync()
        {
            var service = new RelayWorkspaceService(Store(Path), relay);
            View = new DotWorkspaceView(service, new PreviewSecretStore(), () => []);
            Window.Content = View.Main;
            View.Start();
            await UntilAsync(() => View.Conversations.Count == 2);
            Window.UpdateLayout();
        }

        internal async Task UntilAsync(Func<bool> ready)
        {
            while (!ready()) await Task.Delay(10, token);
        }

        internal int CountText(string text) => Controls.OfType<TextBlock>().Count(item => item.IsEffectivelyVisible && item.Text == text);

        internal void Click(string key)
        {
            var button = Controls.OfType<Button>().Single(item => item.IsEffectivelyVisible && AutomationProperties.GetName(item) == DotUi.Text(key));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Window.UpdateLayout();
        }

        internal void Send(bool enter = false)
        {
            Assert.IsTrue(Prompt.Focus());
            Window.KeyTextInput("Synthetic prompt");
            if (!enter) Click("Send");
            else
            {
                Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Window.UpdateLayout();
            }
        }

        internal void AssertWaiting(string status)
        {
            var label = Controls.OfType<TextBlock>().Single(item => item.IsEffectivelyVisible && item.Text == status);
            Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(label));
            var marker = Markers.Single();
            Assert.AreEqual(!Motion.Reduced, marker.Classes.Contains("pulse"));
            Assert.AreEqual(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(marker));
            Assert.AreEqual(0, CountText(DotUi.Text("ExternalTask")));
        }

        private IEnumerable<Border> Markers => Controls.OfType<Border>().Where(item => item.IsEffectivelyVisible && item.Classes.Contains("status-dot"));
        internal void AssertStopped() => Assert.AreEqual(0, Markers.Count());
    }

    private static RelayWorkspaceStore Store(string path) => new(path, new OperatingSystemSessionFileLocks());
    private static DotSendRequest Request(DotWorkspaceState state, Guid id) => new()
    { ConversationId = id, RequestId = Guid.NewGuid(), Text = "Synthetic prompt", ExpectedSettingsIdentity = DotWorkspaceRules.DraftIdentity(state) };
    private static async Task<DotWorkspaceState> Connect(RelayWorkspaceService service, CancellationToken token)
    {
        var saved = await service.SaveSettingsAsync(new() { RelayEndpoint = "https://relay.invalid/v1/", CredentialReference = "fixture-ref", Enabled = true }, _ => Task.CompletedTask, token);
        Assert.IsTrue((await service.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(saved), token)).Connected);
        return await service.ReadAsync(token);
    }

    private sealed class Relay : CoreDot.IDotRelayTransport
    {
        internal bool Block, Fail, Reply, BlockRead, FailRead;
        internal int Sends, SubmissionReads;
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ReleaseRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CoreDot.DotIdentity? _last;
        public async ValueTask<CoreDot.DotDeliveryReceipt> EnqueueAsync(CoreDot.DotSubmission submission, CancellationToken token)
        {
            Sends++;
            _last = submission.Request.Identity;
            if (Block) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); }
            if (Fail) throw new IOException("Synthetic uncertain transmission.");
            return new CoreDot.DotDeliveryReceipt(submission.Request.Identity, Guid.NewGuid());
        }
        public async ValueTask<CoreDot.DotEventPage> ReadEventsAsync(CoreDot.DotPoll poll, CancellationToken token)
        {
            if (_last is not { } identity || identity.Scope != poll.Cursor.Scope || poll.Cursor.Sequence != 0)
                return new CoreDot.DotEventPage(poll.Cursor, []);
            SubmissionReads++;
            if (BlockRead) { Reading.TrySetResult(); await ReleaseRead.Task.WaitAsync(token); }
            if (FailRead) throw new IOException("Synthetic read failure.");
            return new CoreDot.DotEventPage(poll.Cursor, Reply
                ? [new CoreDot.DotEvent(identity, Guid.NewGuid(), 1) { Kind = CoreDot.DotEventKind.Reply, Text = "Synthetic reply" }] : []);
        }
    }
}
