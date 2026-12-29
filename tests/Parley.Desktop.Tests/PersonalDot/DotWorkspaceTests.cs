using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.PersonalDot;
using System.Text.Json;

namespace Parley.Desktop.Tests.PersonalDot;

[TestClass]
public sealed class DotWorkspaceTests
{
    private static readonly DotConnectionSettings Settings = new()
    {
        Sender = "owner@example.test", Recipient = "dot@example.test", UserName = "owner@example.test",
        SmtpHost = "smtp.example.test", ImapHost = "imap.example.test", CredentialReference = "synthetic-ref", Enabled = true
    };

    [TestMethod]
    public async Task TestOnlyAdmitsTheExactSavedConnectionRevision()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var first = new DotWorkspaceService(store, transport);
        var second = new DotWorkspaceService(new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks()), transport);
        var saved = await first.SaveSettingsAsync(Settings, default);
        var expected = DotWorkspaceRules.DraftIdentity(saved);
        var different = Settings with { Recipient = "other-dot@example.test" };
        var changed = await second.SaveSettingsAsync(different, default);
        var refused = await first.TestConnectionAsync(expected, default);
        Assert.IsFalse(refused.Connected);
        Assert.AreEqual(0, transport.Tested.Count);
        var tested = await first.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(changed), default);
        Assert.IsTrue(tested.Connected);
        CollectionAssert.AreEqual(new[] { different }, transport.Tested.ToArray());
        var sameSettingsNewRevision = await second.SaveSettingsAsync(different, default);
        Assert.AreNotEqual(DotWorkspaceRules.DraftIdentity(changed), DotWorkspaceRules.DraftIdentity(sameSettingsNewRevision));
        Assert.IsFalse((await first.TestConnectionAsync(DotWorkspaceRules.DraftIdentity(changed), default)).Connected);
        Assert.AreEqual(1, transport.Tested.Count);
    }

    [TestMethod]
    public async Task UnexpectedConnectionTestFailureRevokesVerificationBeforeNetworkAndBlocksSending()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Failure test", default);
        var expected = await IdentityAsync(service);
        transport.BeforeTest = async () =>
        {
            Assert.IsFalse((await service.ReadAsync(default)).ConnectionVerified);
            throw new UnauthorizedAccessException("Synthetic credential store failure.");
        };
        await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => service.TestConnectionAsync(expected, default));
        Assert.IsFalse((await service.ReadAsync(default)).ConnectionVerified);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => service.SendAsync(new DotSendRequest
        {
            RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = expected, Text = "Not sent"
        }, default));
        Assert.AreEqual(0, transport.Sent.Count);
    }

    [TestMethod]
    public async Task IndependentConversationsAndDurableThreadingSurviveRestart()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var first = await service.CreateConversationAsync("Personal", default);
        var second = await service.CreateConversationAsync("Work", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = first.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Plan my week" }, default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = second.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Review", ContextLabel = "Selected project", ContextText = "Approved only" }, default);
        Assert.AreEqual(2, transport.Sent.Count);
        Assert.AreNotEqual(transport.Sent[0].MessageId, transport.Sent[1].MessageId);
        Assert.IsFalse(transport.Sent[0].Body.Contains("Approved only", StringComparison.Ordinal));
        StringAssert.Contains(transport.Sent[1].Body, "Approved only");
        var resumed = new DotWorkspaceService(store, transport);
        var firstMail = transport.Sent[0];
        transport.Page = new DotPollResult { Cursor = "uid:1", Messages = [Reply(firstMail, "<1@dot.test>", "Answer", true)] };
        var state = await resumed.PollAsync(default);
        Assert.AreEqual("uid:1", state.Cursor);
        Assert.AreEqual(2, state.Conversations.Single(item => item.Id == first.Id).Messages.Count);
        Assert.AreEqual(1, state.Conversations.Single(item => item.Id == second.Id).Messages.Count);
        await resumed.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = first.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Continue" }, default);
        Assert.AreEqual("<1@dot.test>", transport.Sent[2].InReplyTo);
        CollectionAssert.Contains(transport.Sent[2].References.ToArray(), firstMail.MessageId);
    }

    [TestMethod]
    public async Task TwoProjectFreeChatsKeepExactHistoriesAndFollowUpAfterRestartWithoutResending()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var first = await service.CreateConversationAsync("First personal conversation", default);
        var second = await service.CreateConversationAsync("Second personal conversation", default);
        var identity = await IdentityAsync(service);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = first.Id, ExpectedSettingsIdentity = identity, Text = "blue marker" }, default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = second.Id, ExpectedSettingsIdentity = identity, Text = "green marker" }, default);
        var blue = transport.Sent[0];
        var green = transport.Sent[1];
        Assert.AreNotEqual(blue.MessageId, green.MessageId);
        Assert.IsFalse(blue.Body.Contains("green marker", StringComparison.Ordinal));
        Assert.IsFalse(green.Body.Contains("blue marker", StringComparison.Ordinal));
        var blueReply = Reply(blue, "<blue-answer@dot.test>", "blue response", true);
        transport.Page = new DotPollResult { Cursor = "uid:1", Messages = [blueReply] };
        await service.PollAsync(default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = first.Id, ExpectedSettingsIdentity = identity, Text = "blue follow-up" }, default);
        var follow = transport.Sent[2];
        Assert.AreEqual(blueReply.MessageId, follow.InReplyTo);
        Assert.IsFalse(follow.References.Contains(green.MessageId));
        var resumedStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var resumed = new DotWorkspaceService(resumedStore, transport);
        var greenReply = Reply(green, "<green-answer@dot.test>", "green response", true);
        var followReply = Reply(follow, "<blue-follow-up@dot.test>", "blue follow-up response", true);
        transport.Page = new DotPollResult { Cursor = "uid:3", Messages = [greenReply, followReply, blueReply] };
        await resumed.PollAsync(default);
        var state = await resumed.PollAsync(default);
        var blueHistory = state.Conversations.Single(item => item.Id == first.Id).Messages;
        var greenHistory = state.Conversations.Single(item => item.Id == second.Id).Messages;
        CollectionAssert.AreEqual(new[] { "blue marker", "blue response", "blue follow-up", "blue follow-up response" }, blueHistory.Select(item => item.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "green marker", "green response" }, greenHistory.Select(item => item.Text).ToArray());
        Assert.AreEqual(follow.RequestId, blueHistory[^1].RequestId);
        Assert.AreEqual(green.RequestId, greenHistory[^1].RequestId);
        Assert.AreEqual("uid:3", state.Cursor);
        Assert.AreEqual(0, state.Quarantine.Count);
        Assert.AreEqual(3, transport.Sent.Count);
    }

    [TestMethod]
    public async Task GenericMailboxRequiresIndividualAcceptanceAndRejectsCrossThreadSpoof()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var first = await service.CreateConversationAsync("One", default);
        var second = await service.CreateConversationAsync("Two", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = first.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "One" }, default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = second.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Two" }, default);
        var original = transport.Sent[0];
        var body = Report(original.RequestId);
        var valid = Reply(original, "<valid@dot.test>", body, false);
        var spoof = Reply(original, "<spoof@dot.test>", "forged", false) with { From = "attacker@example.test" };
        var cross = Reply(original, "<cross@dot.test>", "other", true) with { References = [original.MessageId, transport.Sent[1].MessageId] };
        transport.Page = new DotPollResult { Cursor = "uid:5", Messages = [valid, spoof, cross, valid] };
        var state = await service.PollAsync(default);
        Assert.AreEqual(3, state.Quarantine.Count);
        Assert.AreEqual(1, state.Quarantine.Count(item => item.CanAccept));
        Assert.AreEqual(1, state.Conversations.Single(item => item.Id == first.Id).Messages.Count);
        var entry = state.Quarantine.Single(item => item.CanAccept);
        Assert.AreEqual(body, entry.Text);
        Assert.IsNull(state.Conversations.Single(item => item.Id == first.Id).LatestReport);
        state = await service.AcceptReplyAsync(new DotAcceptReplyRequest(entry.MessageId, entry.MailboxIdentity), default);
        var conversation = state.Conversations.Single(item => item.Id == first.Id);
        Assert.AreEqual(DotMessageTrust.UserAccepted, conversation.Messages[^1].Trust);
        Assert.AreEqual(DotMessageTrust.UserAccepted, conversation.ReportTrust);
        Assert.AreEqual(DotReportStatus.Working, conversation.LatestReport!.Status);
        Assert.AreEqual(2, transport.Sent.Count);
        state = await service.PollAsync(default);
        Assert.AreEqual(2, state.Conversations.Single(item => item.Id == first.Id).Messages.Count);
        Assert.AreEqual(2, state.Quarantine.Count);
    }

    [TestMethod]
    public async Task UncertainSendIsPersistedBeforeNetworkAndNeverAutomaticallyResent()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport { Outcome = new DotSendResult(DotDeliveryStatus.Uncertain) };
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        transport.BeforeSend = async () =>
        {
            var durable = await store.ReadAsync(default);
            Assert.AreEqual(DotDeliveryStatus.Sending, durable.Conversations.Single().Messages.Single().Delivery);
        };
        var state = await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Send once" }, default);
        var message = state.Conversations.Single().Messages.Single();
        Assert.AreEqual(DotDeliveryStatus.Uncertain, message.Delivery);
        var resumed = new DotWorkspaceService(store, transport);
        await resumed.ReconcileAsync(message.RequestId, default);
        var follow = new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(resumed), Text = "Do not repeat" };
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => resumed.SendAsync(follow, default));
        Assert.AreEqual(1, transport.Sent.Count);
        var verified = Reply(transport.Sent[0], "<verified@dot.test>", "Received", true);
        transport.Page = new DotPollResult { Cursor = "uid:9", Messages = [verified] };
        state = await resumed.PollAsync(default);
        Assert.AreEqual(DotDeliveryStatus.Accepted, state.Conversations.Single().Messages[0].Delivery);
        Assert.AreEqual(1, transport.Sent.Count);
    }

    [TestMethod]
    public async Task LateReplyToOlderRequestCannotBecomeParentOfNewRequest()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "A" }, default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "B" }, default);
        var a = transport.Sent[0];
        var b = transport.Sent[1];
        transport.Page = new DotPollResult { Cursor = "1", Messages = [Reply(a, "<late-a@dot.test>", "Late A", true)] };
        await service.PollAsync(default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "C" }, default);
        Assert.AreEqual(b.MessageId, transport.Sent[2].InReplyTo);
        CollectionAssert.DoesNotContain(transport.Sent[2].References.ToArray(), "<late-a@dot.test>");
    }

    [TestMethod]
    public async Task UnmatchedQuarantineCannotExhaustAdmissionOfMatchedReply()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Question" }, default);
        var identity = DotWorkspaceRules.Identity(Settings);
        await store.UpdateAsync(state => state with
        {
            Quarantine = Enumerable.Range(0, DotWorkspaceRules.MaximumQuarantine).Select(index => new DotQuarantinedMail
            {
                MessageId = $"<unmatched-{index}@dot.test>", MailboxIdentity = identity,
                From = Settings.Recipient, Reason = "Unmatched"
            }).ToArray()
        }, default);
        var valid = Reply(transport.Sent[0], "<matched@dot.test>", "Matched", false);
        var extra = Reply(transport.Sent[0], "<extra@dot.test>", "Unmatched", false) with { InReplyTo = null, References = [] };
        transport.Page = new DotPollResult { Cursor = "new", Messages = [extra, valid] };
        var state = await service.PollAsync(default);
        Assert.AreEqual("new", state.Cursor);
        Assert.AreEqual(DotWorkspaceRules.MaximumQuarantine, state.Quarantine.Count);
        Assert.IsTrue(state.Quarantine.Single(item => item.MessageId == valid.MessageId).CanAccept);
        Assert.AreEqual(1, state.Conversations.Single().Messages.Count);
    }

    [TestMethod]
    public async Task VerifiedReplyCanReplaceConflictingQuarantinedMessageIdButNeverDuplicateAdmittedReply()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Question" }, default);
        var original = transport.Sent[0];
        var valid = Reply(original, "<same@dot.test>", Report(original.RequestId), true);
        var forged = valid with { From = "attacker@example.test", Authenticated = false, Body = "forged" };
        transport.Page = new DotPollResult { Cursor = "1", Messages = [forged] };
        var state = await service.PollAsync(default);
        Assert.AreEqual(1, state.Quarantine.Count);
        Assert.IsFalse(state.Quarantine.Single().CanAccept);
        transport.Page = new DotPollResult { Cursor = "2", Messages = [valid, valid] };
        state = await service.PollAsync(default);
        Assert.AreEqual(0, state.Quarantine.Count);
        var current = state.Conversations.Single();
        Assert.AreEqual(2, current.Messages.Count);
        Assert.AreEqual(DotMessageTrust.Authenticated, current.Messages[^1].Trust);
        Assert.AreEqual(DotMessageTrust.Authenticated, current.ReportTrust);
        Assert.AreEqual(valid.Body, current.Messages[^1].Text);
    }

    [TestMethod]
    public void StrictReportRejectsUnknownFieldsCyclesAndWrongRequest()
    {
        var id = Guid.NewGuid();
        Assert.IsNotNull(DotReportParser.Parse(Report(id), id));
        Assert.IsNull(DotReportParser.Parse(Report(id), Guid.NewGuid()));
        Assert.IsNull(DotReportParser.Parse(Report(id).Replace("\"summary\":", "\"tokens\":123,\"summary\":", StringComparison.Ordinal), id));
        Assert.IsNull(DotReportParser.Parse(Report(id).Replace("\"dependsOn\":[]", "\"dependsOn\":[\"a\"]", StringComparison.Ordinal), id));
        Assert.IsNull(DotReportParser.Parse(Report(id).Replace("\"version\":1", "\"version\":1,\"version\":1", StringComparison.Ordinal), id));
    }

    [TestMethod]
    public async Task ChangedMailboxDoesNotAttachOldQuarantinedReply()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "Send" }, default);
        transport.Page = new DotPollResult { Cursor = "old", Messages = [Reply(transport.Sent[0], "<old@dot.test>", "Old", false)] };
        var state = await service.PollAsync(default);
        var entry = state.Quarantine.Single();
        await service.SaveSettingsAsync(Settings with { Recipient = "another-dot@example.test" }, default);
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => service.AcceptReplyAsync(new DotAcceptReplyRequest(entry.MessageId, entry.MailboxIdentity), default));
        state = await service.ReadAsync(default);
        Assert.IsNull(state.Cursor);
        Assert.IsFalse(state.ConnectionVerified);
        Assert.AreEqual(1, state.Conversations.Single().Messages.Count);
    }

    [TestMethod]
    public async Task LongInboundSubjectCannotChangeStableOutgoingSubject()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport();
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Stable", default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "A" }, default);
        var original = transport.Sent.Single();
        var reply = Reply(original, "<long-subject@dot.test>", "Reply", true) with { Subject = new string('x', 513) };
        transport.Page = new DotPollResult { Cursor = "1", Messages = [reply] };
        await service.PollAsync(default);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(service), Text = "B" }, default);
        Assert.AreEqual(original.Subject, transport.Sent[1].Subject);
        Assert.AreEqual(reply.MessageId, transport.Sent[1].InReplyTo);
    }

    [TestMethod]
    public async Task ExplicitUncertaintyResolutionAllowsSeparateRequestAndKeepsLateOriginalLineage()
    {
        using var folder = new TemporaryDirectory();
        var transport = new FakeTransport { Outcome = new DotSendResult(DotDeliveryStatus.Uncertain) };
        var store = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var service = await ConnectAsync(store, transport);
        var conversation = await service.CreateConversationAsync("Test", default);
        var identity = await IdentityAsync(service);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = identity, Text = "A" }, default);
        var a = transport.Sent[0];
        var state = await service.AbandonUncertainAsync(a.RequestId, default);
        Assert.AreEqual(DotDeliveryStatus.Uncertain, state.Conversations.Single().Messages.Single().Delivery);
        Assert.IsTrue(state.Conversations.Single().Messages.Single().UncertaintyAbandoned);
        Assert.AreEqual(1, transport.Sent.Count);
        transport.Outcome = new DotSendResult(DotDeliveryStatus.Accepted);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = identity, Text = "B" }, default);
        var b = transport.Sent[1];
        Assert.AreNotEqual(a.MessageId, b.MessageId);
        Assert.IsNull(b.InReplyTo);
        var late = Reply(a, "<late-original@dot.test>", Report(a.RequestId), true);
        transport.Page = new DotPollResult { Cursor = "2", Messages = [late] };
        state = await service.PollAsync(default);
        var current = state.Conversations.Single();
        Assert.AreEqual(a.RequestId, current.Messages[^1].RequestId);
        Assert.IsTrue(current.Messages[0].UncertaintyAbandoned);
        Assert.IsNull(current.LatestReport);
        await service.SendAsync(new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = identity, Text = "C" }, default);
        Assert.AreEqual(b.MessageId, transport.Sent[2].InReplyTo);
    }

    [TestMethod]
    public async Task StaleDraftRefusesChangedOrResavedMailboxBeforeDurableSend()
    {
        using var folder = new TemporaryDirectory();
        var firstTransport = new FakeTransport();
        var secondTransport = new FakeTransport();
        var firstStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var secondStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var first = await ConnectAsync(firstStore, firstTransport);
        var second = new DotWorkspaceService(secondStore, secondTransport);
        var conversation = await first.CreateConversationAsync("Test", default);
        var draft = new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(first), Text = "Old draft" };
        await second.SaveSettingsAsync(Settings, default);
        await second.TestConnectionAsync(default);
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => first.SendAsync(draft, default));
        var fresh = draft with { ExpectedSettingsIdentity = await IdentityAsync(first) };
        await second.SaveSettingsAsync(Settings with { Recipient = "other-dot@example.test" }, default);
        await second.TestConnectionAsync(default);
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => first.SendAsync(fresh, default));
        Assert.AreEqual(0, firstTransport.Sent.Count);
        Assert.AreEqual(0, (await first.ReadAsync(default)).Conversations.Single().Messages.Count);
    }

    [TestMethod]
    public async Task SeparateServiceCannotReplaceCredentialWhileSendOwnsOperationLease()
    {
        using var folder = new TemporaryDirectory();
        var firstTransport = new FakeTransport();
        var firstStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var secondStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var first = await ConnectAsync(firstStore, firstTransport);
        var second = new DotWorkspaceService(secondStore, new FakeTransport());
        var conversation = await first.CreateConversationAsync("Test", default);
        var request = new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id, ExpectedSettingsIdentity = await IdentityAsync(first), Text = "Original" };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        firstTransport.BeforeSend = async () => { entered.TrySetResult(); await release.Task; };
        var sending = first.SendAsync(request, default);
        var credentialWrites = 0;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
            var change = Settings with { Recipient = "new-dot@example.test" };
            try
            {
                await second.SaveSettingsAsync(change, _ =>
                {
                    Interlocked.Increment(ref credentialWrites);
                    return Task.CompletedTask;
                }, cancelled.Token);
                Assert.Fail("The second operation acquired an owned mailbox lease.");
            }
            catch (OperationCanceledException error)
            {
                Assert.AreEqual(cancelled.Token, error.CancellationToken);
            }
            Assert.AreEqual(0, credentialWrites);
            Assert.AreEqual(Settings, (await first.ReadAsync(default)).Settings);
        }
        finally { release.TrySetResult(); }
        await sending;
        Assert.AreEqual(Settings, firstTransport.Sent.Single().Settings);
        await second.SaveSettingsAsync(Settings with { Recipient = "new-dot@example.test" }, async _ =>
        {
            Assert.IsFalse((await second.ReadAsync(default)).ConnectionVerified);
            Interlocked.Increment(ref credentialWrites);
        }, default);
        Assert.AreEqual(1, credentialWrites);
        Assert.IsFalse((await second.ReadAsync(default)).ConnectionVerified);
    }

    [TestMethod]
    public async Task ExactRequestIdentityDistinguishesConcurrentAppendAndPreAdmissionRefusal()
    {
        using var folder = new TemporaryDirectory();
        var firstTransport = new FakeTransport();
        var secondTransport = new FakeTransport();
        var firstStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var secondStore = new DotWorkspaceStore(folder.Path, new OperatingSystemSessionFileLocks());
        var first = await ConnectAsync(firstStore, firstTransport);
        var second = new DotWorkspaceService(secondStore, secondTransport);
        var conversation = await first.CreateConversationAsync("Test", default);
        var pending = new DotSendRequest { RequestId = Guid.NewGuid(), ConversationId = conversation.Id,
            ExpectedSettingsIdentity = await IdentityAsync(first), Text = "Original draft" };
        await second.SaveSettingsAsync(Settings, default);
        await second.TestConnectionAsync(default);
        var concurrent = pending with { RequestId = Guid.NewGuid(), ExpectedSettingsIdentity = await IdentityAsync(second), Text = "Other request" };
        await second.SendAsync(concurrent, default);
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => first.SendAsync(pending, default));
        var state = await first.ReadAsync(default);
        Assert.AreEqual(1, state.Conversations.Single().Messages.Count);
        Assert.AreEqual(concurrent.RequestId, state.Conversations.Single().Messages.Single().RequestId);
        Assert.IsFalse(state.Conversations.Single().Messages.Any(item => item.RequestId == pending.RequestId));
        Assert.AreEqual(0, firstTransport.Sent.Count);
        await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => second.SendAsync(concurrent, default));
        Assert.AreEqual(1, secondTransport.Sent.Count);
        Assert.AreEqual($"<{concurrent.RequestId:N}@parley.local>", secondTransport.Sent.Single().MessageId);
    }

    private static async Task<string> IdentityAsync(DotWorkspaceService service) => DotWorkspaceRules.DraftIdentity(await service.ReadAsync(default));

    private static async Task<DotWorkspaceService> ConnectAsync(DotWorkspaceStore store, FakeTransport transport)
    {
        var service = new DotWorkspaceService(store, transport);
        await service.SaveSettingsAsync(Settings, default);
        Assert.IsTrue((await service.TestConnectionAsync(default)).Connected);
        return service;
    }

    private static DotIncomingMail Reply(DotOutgoingMail original, string id, string body, bool authenticated) => new()
    {
        MessageId = id, From = Settings.Recipient, Body = body, Subject = original.Subject, InReplyTo = original.MessageId,
        References = [original.MessageId], ReceivedAt = DateTimeOffset.UtcNow, Authenticated = authenticated
    };

    private static string Report(Guid id)
    {
        var json = JsonSerializer.Serialize(new
        {
            version = 1, requestId = id, status = "working", summary = "Reported progress",
            tasks = new[] { new { taskId = "a", title = "Check", agent = "Reviewer", state = "running", dependsOn = Array.Empty<string>() } }
        });
        return $"Update\n{DotReportParser.Marker}{json}\n```";
    }

    private sealed class FakeTransport : IDotMailTransport
    {
        internal List<DotOutgoingMail> Sent { get; } = [];
        internal List<DotConnectionSettings> Tested { get; } = [];
        internal DotSendResult Outcome { get; set; } = new(DotDeliveryStatus.Accepted);
        internal DotPollResult Page { get; set; } = new();
        internal Func<Task>? BeforeSend { get; set; }
        internal Func<Task>? BeforeTest { get; set; }
        public async Task<DotConnectionResult> TestAsync(DotConnectionSettings settings, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Tested.Add(settings);
            if (BeforeTest is not null)
                await BeforeTest();
            return new DotConnectionResult(true);
        }
        public async Task<DotSendResult> SendAsync(DotOutgoingMail mail, CancellationToken token)
        {
            if (BeforeSend is not null)
                await BeforeSend();
            Sent.Add(mail);
            return Outcome;
        }
        public Task<DotPollResult> PollAsync(DotPollRequest request, CancellationToken token) => Task.FromResult(Page);
        public Task<DotSendResult> ReconcileAsync(DotReconcileRequest request, CancellationToken token) => Task.FromResult(new DotSendResult(DotDeliveryStatus.Uncertain));
    }
}
