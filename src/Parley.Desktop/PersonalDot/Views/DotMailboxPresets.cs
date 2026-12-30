namespace Parley.Desktop.PersonalDot.Views;

internal static class DotMailboxPresets
{
    internal static IReadOnlyList<DotMailboxPreset> All { get; } =
    [
        new("gmail", "Gmail", DotMailboxFields.Gmail, ["gmail.com", "googlemail.com"],
            "https://support.google.com/accounts/answer/185833", "GooglePasswordInstructions"),
        new("yahoo", "Yahoo Mail", new("smtp.mail.yahoo.com", "465", "imap.mail.yahoo.com", "993"), ["yahoo.com"],
            "https://help.yahoo.com/kb/imap-settings-sln4075.html", "YahooPasswordInstructions"),
        new("mailru", "Mail.ru", new("smtp.mail.ru", "465", "imap.mail.ru", "993"), ["mail.ru"],
            "https://help.mail.ru/mail/login/mailer/", "MailRuPasswordInstructions"),
        new("fastmail", "Fastmail", new("smtp.fastmail.com", "465", "imap.fastmail.com", "993"), ["fastmail.com"],
            "https://www.fastmail.help/hc/en-us/articles/1500000277762-Setting-up-Samsung-Email", "FastmailPasswordInstructions"),
        new("icloud", "iCloud Mail", new("smtp.mail.me.com", "587", "imap.mail.me.com", "993"), ["icloud.com"],
            "https://support.apple.com/en-la/102525", "ApplePasswordInstructions"),
        new("yandex", "Yandex Mail", new("smtp.yandex.com", "465", "imap.yandex.com", "993"), ["yandex.com", "yandex.ru", "ya.ru"],
            "https://www.yandex.com/support/yandex-360/customers/mail/en/mail-clients/others", "YandexPasswordInstructions"),
    ];

    internal static DotMailboxPreset? ForId(string? id) => All.FirstOrDefault(preset => preset.Id == id);

    internal static DotMailboxPreset? Detect(string? address)
    {
        var sender = address?.Trim() ?? "";
        var at = sender.IndexOf('@');
        if (at <= 0 || at != sender.LastIndexOf('@') || sender.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
            return null;
        var domain = sender[(at + 1)..];
        return All.FirstOrDefault(preset => preset.Domains.Contains(domain, StringComparer.OrdinalIgnoreCase));
    }
}
