using Avalonia;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class PersonalDotPresentationTests
{
    [TestMethod]
    public void ConnectionDiagnosticsDisplayOnlyAllowlistedLocalizedKeysForExactRevision()
    {
        var state = new DotWorkspaceState { ConnectionRevision = Guid.NewGuid() };
        var identity = DotWorkspaceRules.DraftIdentity(state);
        string[] allowed = ["MailTestInvalidSettings", "MailTestCredentialReadFailed", "MailTestCredentialMissing",
            "MailTestSmtpTlsFailed", "MailTestSmtpRevocationUnavailable", "MailTestSmtpConnectFailed", "MailTestSmtpAuthFailed",
            "MailTestImapTlsFailed", "MailTestImapRevocationUnavailable", "MailTestImapConnectFailed", "MailTestImapAuthFailed", "MailTestInboxFailed"];
        foreach (var key in allowed)
        {
            Assert.AreEqual(key, DotStatusPresentation.Connection(identity, state, new DotConnectionResult(false, key)));
            Assert.AreNotEqual("Dot" + key, DotUi.Text(key));
            Assert.IsFalse(string.IsNullOrWhiteSpace(DotUi.Text(key)));
        }
        Assert.AreEqual("MailConnectionTestFailed", DotStatusPresentation.Connection(identity, state,
            new DotConnectionResult(false, "raw provider exception with synthetic sensitive detail")));
        Assert.AreEqual("MailConnectionChanged", DotStatusPresentation.Connection(identity, state with { ConnectionRevision = Guid.NewGuid() },
            new DotConnectionResult(false, "MailTestSmtpRevocationUnavailable")));
        Assert.AreEqual("ConnectionVerified", DotStatusPresentation.Connection(identity, state with { ConnectionVerified = true },
            new DotConnectionResult(true, "MailTestSmtpRevocationUnavailable")));
        Assert.AreEqual("MailConnectionTestFailed", DotStatusPresentation.Connection(identity, state,
            new DotConnectionResult(true, "MailTestSmtpRevocationUnavailable")));
    }

    [TestMethod]
    public void AcceptedMailIsNotReportedWorkingAndOldReportDoesNotDriveNewRequest()
    {
        var previous = Guid.NewGuid();
        var latest = Guid.NewGuid();
        var report = new DotReport { RequestId = previous, Status = DotReportStatus.Working };
        var old = new DotMessage { RequestId = previous, Role = DotMessageRole.User, Delivery = DotDeliveryStatus.Accepted };
        var next = new DotMessage { RequestId = latest, Role = DotMessageRole.User, Delivery = DotDeliveryStatus.Accepted };
        var conversation = new DotConversation { Messages = [old, next], LatestReport = report };
        Assert.AreEqual("AwaitingReply", DotStatusPresentation.For(conversation));
        var uncertain = next with { Delivery = DotDeliveryStatus.Uncertain };
        Assert.AreEqual("Uncertain", DotStatusPresentation.For(conversation with { Messages = [old, uncertain] }));
        var actual = report with { RequestId = latest, Status = DotReportStatus.Question };
        Assert.AreEqual("NeedsInput", DotStatusPresentation.For(conversation with { LatestReport = actual }));
    }

    [TestMethod]
    public void GenericAcceptedDeliveryLabelsDoNotClaimSmtpReceipt()
    {
        Assert.AreEqual("delivery status resolved", DotUi.Text("DeliveryAccepted"));
        Assert.AreEqual("Delivery status resolved", DotUi.Text("DeliveryConfirmed"));
        Assert.IsFalse(DotUi.Text("DeliveryResolvedHelp").Contains("SMTP", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public void GraphPositionUpdatesAreRetainedUntilExplicitResetAndFitIsBounded()
    {
        var first = new DotTaskReport { TaskId = "first" };
        var second = new DotTaskReport { TaskId = "second", DependsOn = ["first"] };
        var layout = new DotGraphLayout();
        layout.Update([first, second]);
        var moved = new Point(-300, 200);
        layout.Move("first", moved);
        layout.Update([first with { State = "done" }, second]);
        Assert.AreEqual(moved, layout.Positions["first"]);
        var fitted = DotGraphLayout.Fit(layout.Positions, new Size(360, 260));
        Assert.IsTrue(double.IsFinite(fitted.Scale) && fitted.Scale is >= 0.15 and <= 1);
        layout.Reset([first, second]);
        Assert.AreNotEqual(moved, layout.Positions["first"]);
        var other = new DotGraphLayout();
        other.Update([first]);
        layout.Move("first", moved);
        Assert.AreNotEqual(layout.Positions["first"], other.Positions["first"]);
    }

    [TestMethod]
    public void ExplicitProjectFileSelectionRejectsSiblingAndSymbolicLink()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "project");
        var sibling = Path.Combine(root, "sibling.txt");
        var inside = Path.Combine(project, "notes.txt");
        Directory.CreateDirectory(project);
        try
        {
            File.WriteAllText(inside, "Selected");
            File.WriteAllText(sibling, "Not selected");
            Assert.IsTrue(DotContextFiles.IsInside(project, inside));
            Assert.IsFalse(DotContextFiles.IsInside(project, sibling));
            if (!OperatingSystem.IsWindows())
            {
                var link = Path.Combine(project, "outside.txt");
                File.CreateSymbolicLink(link, sibling);
                Assert.IsFalse(DotContextFiles.IsInside(project, link));
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public async Task BoundProjectFileRefusesPathSubstitutionAndReadsOriginalRegularFile()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "project");
        var nested = Path.Combine(project, "nested");
        var old = Path.Combine(project, "original-nested");
        var outside = Path.Combine(root, "outside");
        var path = Path.Combine(nested, "notes.txt");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(outside);
        try
        {
            File.WriteAllText(path, "authorized");
            File.WriteAllText(Path.Combine(outside, "notes.txt"), "not authorized");
            using var file = DotContextFiles.Open(project, path);
            var bytes = await file.ReadAsync(CancellationToken.None);
            CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes("authorized"), bytes);
            if (!OperatingSystem.IsWindows())
            {
                Directory.Move(nested, old);
                Directory.CreateSymbolicLink(nested, outside);
                await Assert.ThrowsExactlyAsync<IOException>(() => file.ReadAsync(CancellationToken.None));
                Directory.Delete(nested);
                Directory.Move(old, nested);
            }
            else
            {
                File.Move(path, Path.Combine(nested, "previous.txt"));
                File.WriteAllText(path, "replacement");
                await Assert.ThrowsExactlyAsync<IOException>(() => file.ReadAsync(CancellationToken.None));
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void HardlinkedContextFileIsRefused()
    {
        if (OperatingSystem.IsWindows())
            Assert.Inconclusive("Unix hardlink fixture.");
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "project");
        var outside = Path.Combine(root, "private.txt");
        var alias = Path.Combine(project, "linked.txt");
        Directory.CreateDirectory(project);
        try
        {
            File.WriteAllText(outside, "outside");
            Assert.AreEqual(0, CreateLink(outside, alias));
            Assert.ThrowsExactly<IOException>(() => DotContextFiles.Open(project, alias));
            Assert.AreEqual("outside", File.ReadAllText(outside));
        }
        finally { Directory.Delete(root, true); }
    }

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int CreateLink([MarshalAs(UnmanagedType.LPUTF8Str)] string original, [MarshalAs(UnmanagedType.LPUTF8Str)] string link);

    [TestMethod]
    public void DefaultDraftHasNoProjectOrAttachments()
    {
        var draft = new DotChatDraft();
        Assert.IsNull(draft.Context.Project);
        Assert.AreEqual("", draft.Context.Brief);
        Assert.AreEqual(0, draft.Context.Files.Count);
        Assert.AreEqual("Message only", draft.Context.Label);
        Assert.IsNull(draft.ExpectedSettingsIdentity);
    }
}
