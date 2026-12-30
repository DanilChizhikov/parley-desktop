using System.Globalization;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed record DotMailboxFields(string SmtpHost, string SmtpPort, string ImapHost, string ImapPort)
{
    internal static DotMailboxFields Empty { get; } = new("", "465", "", "993");
    internal static DotMailboxFields Gmail { get; } = new("smtp.gmail.com", "465", "imap.gmail.com", "993");
    internal bool HasHosts => !string.IsNullOrWhiteSpace(SmtpHost) || !string.IsNullOrWhiteSpace(ImapHost);

    internal static DotMailboxFields From(DotConnectionSettings settings) =>
        new(settings.SmtpHost, settings.SmtpPort.ToString(CultureInfo.InvariantCulture),
            settings.ImapHost, settings.ImapPort.ToString(CultureInfo.InvariantCulture));

    internal bool Matches(DotMailboxFields other) =>
        string.Equals(SmtpHost.Trim(), other.SmtpHost.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(ImapHost.Trim(), other.ImapHost.Trim(), StringComparison.OrdinalIgnoreCase) &&
        SmtpPort.Trim() == other.SmtpPort.Trim() && ImapPort.Trim() == other.ImapPort.Trim();

    internal bool TryGetPorts(out int smtp, out int imap)
    {
        var smtpValid = int.TryParse(SmtpPort, NumberStyles.None, CultureInfo.InvariantCulture, out smtp) && smtp is 465 or 587;
        var imapValid = int.TryParse(ImapPort, NumberStyles.None, CultureInfo.InvariantCulture, out imap) && imap is 993 or 143;
        return smtpValid && imapValid;
    }
}
