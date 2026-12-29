using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PersonalDotConnectionViewTests
{
    [TestMethod]
    [DataRow("fixture@gmail.com", "gmail", "smtp.gmail.com", "465", "imap.gmail.com", "993")]
    [DataRow("fixture@GOOGLEMAIL.COM", "gmail", "smtp.gmail.com", "465", "imap.gmail.com", "993")]
    [DataRow("fixture@yahoo.com", "yahoo", "smtp.mail.yahoo.com", "465", "imap.mail.yahoo.com", "993")]
    [DataRow("fixture@mail.ru", "mailru", "smtp.mail.ru", "465", "imap.mail.ru", "993")]
    [DataRow("fixture@fastmail.com", "fastmail", "smtp.fastmail.com", "465", "imap.fastmail.com", "993")]
    [DataRow("fixture@icloud.com", "icloud", "smtp.mail.me.com", "587", "imap.mail.me.com", "993")]
    [DataRow("fixture@yandex.com", "yandex", "smtp.yandex.com", "465", "imap.yandex.com", "993")]
    [DataRow("fixture@yandex.ru", "yandex", "smtp.yandex.com", "465", "imap.yandex.com", "993")]
    [DataRow("fixture@ya.ru", "yandex", "smtp.yandex.com", "465", "imap.yandex.com", "993")]
    public void PresetsProvideExactTlsEndpoints(string sender, string id, string smtp, string smtpPort, string imap, string imapPort)
    {
        var initial = DotMailboxConfiguration.Load(new DotConnectionSettings());
        var draft = initial.WithSender(sender);
        Assert.AreEqual(id, draft.Preset?.Id);
        Assert.IsFalse(draft.ShowAdvanced);
        Assert.AreEqual(new DotMailboxFields(smtp, smtpPort, imap, imapPort), draft.Fields);
        var settings = draft.Build("dot@example.com")!;
        Assert.AreEqual(sender, settings.UserName);
    }

    [TestMethod]
    [DataRow("fixture@gmail.com.example")]
    [DataRow("fixture@notgmail.com")]
    [DataRow("fixture@yahoo.com@other.example")]
    [DataRow("@gmail.com")]
    [DataRow("fixture @gmail.com")]
    [DataRow("fixture@sub.mail.ru")]
    [DataRow("fixture@company.example")]
    public void UnknownOrMalformedAddressRequiresExplicitProviderChoice(string sender)
    {
        var draft = DotMailboxConfiguration.Load(new DotConnectionSettings()).WithSender(sender);
        Assert.IsNull(draft.Preset);
        Assert.IsTrue(draft.ShowAdvanced);
        Assert.AreEqual(DotMailboxFields.Empty, draft.Fields);
    }

    [TestMethod]
    public void StoredManualEndpointsRemainUntilExplicitPresetChoice()
    {
        var saved = new DotConnectionSettings { Sender = "fixture@gmail.com", SmtpHost = "smtp.custom.example", ImapHost = "imap.custom.example", SmtpPort = 587, ImapPort = 143 };
        var draft = DotMailboxConfiguration.Load(saved);
        Assert.IsTrue(draft.ShowAdvanced);
        Assert.AreEqual(DotMailboxFields.From(saved), draft.Fields);
        var next = draft.WithSender("other@googlemail.com");
        Assert.AreEqual(draft.Fields, next.Fields);
        var configured = next.Build("dot@example.com")!;
        Assert.AreEqual("other@googlemail.com", configured.UserName);
        Assert.AreEqual("smtp.custom.example", configured.SmtpHost);
        Assert.AreEqual(143, configured.ImapPort);
        var chosen = next.WithManual(false);
        Assert.AreEqual(DotMailboxFields.Gmail, chosen.Fields);
        Assert.IsFalse(chosen.ShowAdvanced);
        var unknown = chosen.WithSender("other@company.example");
        Assert.IsTrue(unknown.ShowAdvanced);
        Assert.AreEqual(DotMailboxFields.Empty, unknown.Fields);
    }

    [TestMethod]
    public void ExplicitProviderForCustomDomainCanBeRestoredWithoutGuessing()
    {
        var initial = DotMailboxConfiguration.Load(new DotConnectionSettings()).WithSender("sender@custom.example");
        Assert.IsNull(initial.Preset);
        var chosen = initial.WithProvider("fastmail", false);
        var saved = chosen.Build("dot@example.com")!;
        var reopened = DotMailboxConfiguration.Load(saved);
        Assert.AreEqual("fastmail", reopened.Preset?.Id);
        Assert.IsFalse(reopened.AutoProvider);
        Assert.AreEqual(chosen.Fields, reopened.Fields);
        var other = reopened.WithProvider(null, false);
        Assert.IsTrue(other.ShowAdvanced);
        Assert.AreEqual(DotMailboxFields.Empty, other.Fields);
        var auto = reopened.WithProvider(null, true);
        Assert.IsNull(auto.Preset);
        Assert.IsTrue(auto.ShowAdvanced);
        Assert.AreEqual(DotMailboxFields.Empty, auto.Fields);
        Assert.IsFalse(auto.ManualOverride);
        var recognized = auto.WithSender("sender@yahoo.com");
        Assert.AreEqual("yahoo", recognized.Preset?.Id);
        Assert.IsFalse(recognized.ShowAdvanced);
        Assert.AreEqual("smtp.mail.yahoo.com", recognized.Fields.SmtpHost);
        Assert.AreNotEqual(saved.CredentialReference, recognized.Build(saved.Recipient, saved)!.CredentialReference);
        var manual = reopened.WithFields(new DotMailboxFields("smtp.custom.example", "587", "imap.custom.example", "143"));
        var autoManual = manual.WithProvider(null, true).WithSender("sender@yahoo.com");
        Assert.IsTrue(autoManual.ShowAdvanced);
        Assert.AreEqual(manual.Fields, autoManual.Fields);
    }

    [TestMethod]
    public void LegacyCredentialIdentitySurvivesReopenCaseAndRecipientChanges()
    {
        var saved = new DotConnectionSettings
        {
            Sender = "fixture@gmail.com", UserName = "FIXTURE@gmail.com", Recipient = "dot@example.com",
            SmtpHost = "SMTP.gmail.com", SmtpPort = 465, ImapHost = "IMAP.gmail.com", ImapPort = 993, Enabled = true
        };
        saved = saved with { CredentialReference = DotMailIdentity.CredentialReference(saved) };
        var reopened = DotMailboxConfiguration.Load(saved);
        Assert.AreEqual(saved, reopened.Build(saved.Recipient, saved));
        var caseEdit = reopened.WithSender("FIXTURE@GMAIL.COM");
        Assert.AreEqual(saved, caseEdit.Build(saved.Recipient, saved));
        Assert.AreEqual(saved with { Recipient = "new-dot@example.com" }, caseEdit.Build("new-dot@example.com", saved));
        var another = reopened.WithSender("another@gmail.com").Build(saved.Recipient, saved)!;
        Assert.AreEqual(another.Sender, another.UserName);
        Assert.AreNotEqual(saved.CredentialReference, another.CredentialReference);
        var changedServer = reopened.WithProvider("fastmail", false).Build(saved.Recipient, saved)!;
        Assert.AreNotEqual(saved.CredentialReference, changedServer.CredentialReference);
    }

    [TestMethod]
    public async Task PrimaryFormHidesTechnicalFieldsClearsPasswordAndKeepsFooterVisible()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(VerifyFormAsync, timeout.Token);
    }

    [TestMethod]
    public async Task SavedConnectionRecheckUsesDisplayedRevisionAndBusyOrInvalidDraftCannotTest()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await DialogTests.RunAsync(VerifyRecheckAsync, timeout.Token);
    }

    private static Task<bool> VerifyRecheckAsync()
    {
        var settings = DotMailboxConfiguration.Load(new DotConnectionSettings()).WithSender("fixture@gmail.com").Build("dot@example.com")!;
        var state = new DotWorkspaceState { Settings = settings, ConnectionRevision = Guid.NewGuid(), ConnectionVerified = true };
        var view = new DotConnectionView();
        var window = new Window { Width = 520, Height = 460, Content = view };
        window.Show();
        try
        {
            view.Show(state, preserveFields: false);
            window.UpdateLayout();
            Button FindButton(string name) => view.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetName(item) == name);
            var test = FindButton("Test connection");
            var save = FindButton("Save & test connection");
            Assert.IsTrue(test.IsEffectivelyVisible && test.IsEnabled);
            Assert.IsFalse(save.IsEffectivelyVisible);
            string? expected = null;
            view.TestRequested += value => expected = value;
            test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(DotWorkspaceRules.DraftIdentity(state), expected);
            view.Status(DotUi.Text("ConnectionVerified"));
            var lostVerification = state with { ConnectionRevision = Guid.NewGuid(), ConnectionVerified = false };
            view.Show(lostVerification, preserveFields: true);
            Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == DotUi.Text("ConnectionUnverified")));
            Assert.IsFalse(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == DotUi.Text("ConnectionVerified")));
            view.Show(state, preserveFields: true, busy: true);
            Assert.IsFalse(test.IsEnabled);
            expected = null;
            test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsNull(expected);
            view.Show(state, preserveFields: true);
            var recipient = view.GetVisualDescendants().OfType<TextBox>().Single(field => AutomationProperties.GetName(field) == "Personal Dotmail recipient");
            recipient.Text = "invalid";
            Assert.IsFalse(test.IsEffectivelyVisible);
            Assert.IsTrue(save.IsEffectivelyVisible);
            Assert.IsFalse(save.IsEnabled);
            Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Enter the personal Dotmail email address."));
            recipient.Text = "another@example.com";
            Assert.IsTrue(save.IsEnabled);
            return Task.FromResult(true);
        }
        finally { window.Close(); }
    }

    private static Task<bool> VerifyFormAsync()
    {
        const string synthetic = "synthetic-second-password";
        var view = new DotConnectionView();
        var window = new Window { Width = 520, Height = 460, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var fields = view.GetVisualDescendants().OfType<TextBox>().ToArray();
            TextBox Field(string name) => fields.Single(field => AutomationProperties.GetName(field) == name);
            var sender = Field("Verified sender email");
            var recipient = Field("Personal Dotmail recipient");
            var password = Field("App password");
            var smtp = Field("SMTP host");
            sender.Text = "fixture@gmail.com";
            recipient.Text = "dot@example.com";
            password.Text = "synthetic-password-not-saved";
            window.UpdateLayout();
            Assert.IsTrue(sender.IsEffectivelyVisible && recipient.IsEffectivelyVisible && password.IsEffectivelyVisible);
            Assert.IsFalse(smtp.IsEffectivelyVisible);
            Assert.AreEqual("smtp.gmail.com", smtp.Text);
            Assert.IsFalse(fields.Any(field => AutomationProperties.GetName(field) == "Mailbox login (same sender address)"));
            var save = view.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Save & test connection");
            Assert.IsTrue(save.IsEffectivelyVisible && save.IsEnabled);
            var position = save.TranslatePoint(new Point(0, 0), window);
            Assert.IsTrue(position is { } top && top.Y + save.Bounds.Height < window.Bounds.Height);
            sender.Text = "another@gmail.com";
            Assert.AreEqual("", password.Text);
            Assert.IsFalse(save.IsEnabled);
            Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Enter an app password for this mailbox and server configuration."));
            password.Text = synthetic;
            DotConnectionSettings? submitted = null;
            string? secret = null;
            view.SaveRequested += (settings, value) => { submitted = settings; secret = value; };
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsNotNull(submitted);
            Assert.AreEqual("another@gmail.com", submitted.UserName);
            Assert.AreEqual(465, submitted.SmtpPort);
            Assert.AreEqual(993, submitted.ImapPort);
            Assert.AreEqual(synthetic, secret);
            Assert.IsFalse(System.Text.Json.JsonSerializer.Serialize(submitted).Contains(synthetic, StringComparison.Ordinal));
            Assert.AreEqual("", password.Text);
            sender.Text = "another@custom.example";
            window.UpdateLayout();
            Assert.IsTrue(smtp.IsEffectivelyVisible);
            Assert.AreEqual("", smtp.Text);
            Assert.IsFalse(save.IsEnabled);
            return Task.FromResult(true);
        }
        finally { window.Close(); }
    }
}
