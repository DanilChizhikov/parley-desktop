using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed record DotMailboxConfiguration(string Sender, DotMailboxFields Fields, bool ManualOverride, string? ProviderId = null, bool AutoProvider = true)
{
    internal DotMailboxPreset? Preset => AutoProvider ? DotMailboxPresets.Detect(Sender) : DotMailboxPresets.ForId(ProviderId);
    internal bool ShowAdvanced => Preset is null || ManualOverride;

    internal static DotMailboxConfiguration Load(DotConnectionSettings settings)
    {
        var stored = DotMailboxFields.From(settings);
        var preset = DotMailboxPresets.Detect(settings.Sender);
        if (!stored.HasHosts && preset is not null)
            return new DotMailboxConfiguration(settings.Sender, preset.Fields, false);
        if (stored.HasHosts && (preset is null || !stored.Matches(preset.Fields)))
        {
            var selected = DotMailboxPresets.All.FirstOrDefault(candidate => stored.Matches(candidate.Fields));
            if (selected is not null)
                return new DotMailboxConfiguration(settings.Sender, stored, false, selected.Id, false);
            return new DotMailboxConfiguration(settings.Sender, stored, true);
        }
        return new DotMailboxConfiguration(settings.Sender, stored, false);
    }

    internal DotMailboxConfiguration WithSender(string sender)
    {
        var next = this with { Sender = sender };
        var fields = ManualOverride ? Fields : next.Preset?.Fields ?? DotMailboxFields.Empty;
        return next with { Fields = fields };
    }

    internal DotMailboxConfiguration WithProvider(string? providerId, bool automatic)
    {
        var next = this with { ProviderId = providerId, AutoProvider = automatic };
        if (next.Preset is { } preset)
            return next with { Fields = preset.Fields, ManualOverride = false };
        return ManualOverride ? next : next with { Fields = DotMailboxFields.Empty, ManualOverride = false };
    }

    internal DotMailboxConfiguration WithManual(bool enabled)
    {
        if (Preset is not { } preset)
            return this;
        return enabled ? this with { ManualOverride = true } : this with { ManualOverride = false, Fields = preset.Fields };
    }

    internal DotMailboxConfiguration WithFields(DotMailboxFields fields) => this with { Fields = fields, ManualOverride = true };

    internal DotConnectionSettings? Build(string recipient, DotConnectionSettings? loaded = null)
    {
        if (!Fields.TryGetPorts(out var smtp, out var imap))
            return null;
        var sender = Sender.Trim();
        var settings = new DotConnectionSettings
        {
            Sender = sender, Recipient = recipient.Trim(), UserName = sender,
            SmtpHost = Fields.SmtpHost.Trim(), SmtpPort = smtp,
            ImapHost = Fields.ImapHost.Trim(), ImapPort = imap, Enabled = true,
        };
        if (loaded is not null && string.Equals(sender, loaded.Sender, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(loaded.UserName, loaded.Sender, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(settings.SmtpHost, loaded.SmtpHost, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(settings.ImapHost, loaded.ImapHost, StringComparison.OrdinalIgnoreCase) &&
            smtp == loaded.SmtpPort && imap == loaded.ImapPort)
        {
            settings = loaded with { Recipient = settings.Recipient, Enabled = true };
        }
        return settings with { CredentialReference = DotMailIdentity.CredentialReference(settings) };
    }
}
