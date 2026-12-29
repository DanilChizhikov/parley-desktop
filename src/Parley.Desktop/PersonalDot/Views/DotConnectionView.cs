using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Parley.Desktop.Appearance;
using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotConnectionView : UserControl
{
    private readonly TextBox _sender = new();
    private readonly TextBox _recipient = new();
    private readonly TextBox _smtp = new();
    private readonly TextBox _smtpPort = new();
    private readonly TextBox _imap = new();
    private readonly TextBox _imapPort = new();
    private readonly TextBox _password = new() { PasswordChar = '●' };
    private readonly ComboBox _providerChoice = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _provider = DotUi.Body("", "info small");
    private readonly TextBlock _passwordCleared = DotUi.Body(DotUi.Text("PasswordCleared"), "warning small");
    private readonly ContentControl _connectionStatus = new();
    private readonly TextBlock _status = DotUi.Body("", "muted small");
    private readonly TextBlock _passwordInstructions = DotUi.Body("", "muted small");
    private readonly Button _providerHelp = DotUi.Button("ProviderPasswordHelp", "quiet compact", IconGeometry.ArrowUpRight);
    private readonly CheckBox _advancedToggle = new() { Content = DotUi.Text("AdvancedMailSettings") };
    private readonly StackPanel _advanced;
    private readonly Button _save = DotUi.Button("SaveAndTestConnection", "primary");
    private readonly Button _test = DotUi.Button("TestConnection", "primary");
    private readonly Button _disconnect = DotUi.Button("Disconnect", "compact");

    private DotConnectionSettings _loaded = new();
    private DotMailboxConfiguration _mailbox = DotMailboxConfiguration.Load(new DotConnectionSettings());
    private bool _verified;
    private bool _busy;
    private string _loadedIdentity = "";
    private string? _resultMessage;
    private bool _loading;
    private bool _clearingPassword;

    internal event Action<DotConnectionSettings, string>? SaveRequested;
    internal event Action<string>? TestRequested;
    internal event Action? DisconnectRequested;
    internal event Action? BackRequested;

    internal DotConnectionView()
    {
        var title = DotUi.Label("SettingsTitle", "title");
        var back = DotUi.Button("Back", "quiet compact");
        back.Click += (_, _) => BackRequested?.Invoke();
        var heading = DotUi.Row(title, back);
        var description = DotUi.Body(DotUi.Text("ConnectionHelp"), "muted");
        var shield = new LineIcon { Data = IconGeometry.Shield, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top };
        shield.Classes.Add("muted");
        var notice = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6,
            Children = { shield, DotUi.Body(DotUi.Text("MailTrustHelp"), "dot-meta") } };
        Grid.SetColumn(notice.Children[1], 1);
        _sender.PlaceholderText = "you@example.com";
        _recipient.PlaceholderText = "your-dot@dotmail.com";
        _password.PlaceholderText = DotUi.Text("AppPasswordPlaceholder");
        _smtp.PlaceholderText = "smtp.example.com";
        _imap.PlaceholderText = "imap.example.com";
        _passwordCleared.IsVisible = false;
        _providerChoice.ItemsSource = new[] { DotUi.Text("ProviderAuto") }.Concat(DotMailboxPresets.All.Select(preset => preset.Name)).Append(DotUi.Text("ProviderOther")).ToArray();
        AutomationProperties.SetName(_providerChoice, DotUi.Text("MailProvider"));
        _advanced = new StackPanel { Spacing = 10, Children =
        {
            DotUi.Body(DotUi.Text("ManualMailHelp"), "muted small"),
            ServerFields(("SmtpHost", _smtp), ("SmtpPort", _smtpPort)),
            ServerFields(("ImapHost", _imap), ("ImapPort", _imapPort))
        }};
        var name = DotUi.Label("Name", "heading");
        name.FontSize = 14;
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { DotUi.Mark(), name } };
        var fieldGroup = new StackPanel { Spacing = 8, Children =
        {
            DotUi.Row(identity, _connectionStatus),
            Field("Sender", _sender),
            Field("Recipient", _recipient),
            new StackPanel { Spacing = 5, Children = { DotUi.Label("MailProvider", "small muted"), _providerChoice } },
            _provider,
            Field("Password", _password),
            DotUi.Body(DotUi.Text("PasswordHelp"), "muted small"),
            _passwordCleared,
            _passwordInstructions,
            _providerHelp,
            _advancedToggle,
            _advanced,
            notice
        }};
        var body = new StackPanel { Margin = new Thickness(16, 28, 16, 16), MaxWidth = 690, HorizontalAlignment = HorizontalAlignment.Stretch, Spacing = 6, Children =
        {
            heading, description, DotUi.Card(fieldGroup)
        }};
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var actions = new WrapPanel { Children = { _save, _test, _disconnect } };
        _disconnect.Classes.Remove("compact");
        _save.Margin = _test.Margin = _disconnect.Margin = new Thickness(0, 0, 8, 6);
        var footerBody = new StackPanel { MaxWidth = 690, Spacing = 5, Children = { _status, actions } };
        var footer = new Border { Padding = new Thickness(16, 10, 16, 9), BorderThickness = new Thickness(0, 1, 0, 0), Child = footerBody };
        footer[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        footer[!Border.BackgroundProperty] = new DynamicResourceExtension("ParleyCardBrush");
        var page = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { scroll, footer } };
        Grid.SetRow(footer, 1);
        Content = page;
        ObserveText(_sender, SenderChanged);
        ObserveText(_recipient, () =>
        {
            if (!_loading)
            {
                _resultMessage = null;
                ClearPassword();
            }
            Refresh();
        });
        ObserveText(_password, () =>
        {
            if (!_loading && !_clearingPassword && !string.IsNullOrEmpty(_password.Text))
            {
                _resultMessage = null;
                _passwordCleared.IsVisible = false;
            }
            Refresh();
        });
        ObserveText(_smtp, EndpointsChanged);
        ObserveText(_smtpPort, EndpointsChanged);
        ObserveText(_imap, EndpointsChanged);
        ObserveText(_imapPort, EndpointsChanged);
        _advancedToggle.IsCheckedChanged += (_, _) => AdvancedChanged();
        _providerChoice.SelectionChanged += (_, _) => ProviderChanged();
        _providerHelp.Click += async (_, _) => await OpenProviderHelpAsync();
        _save.Click += (_, _) => Save();
        _test.Click += (_, _) =>
        {
            if (!_busy && _loaded.Enabled && !IsDirty())
                TestRequested?.Invoke(_loadedIdentity);
        };
        _disconnect.Click += (_, _) => DisconnectRequested?.Invoke();
        Show(new DotWorkspaceState(), preserveFields: false);
    }

    internal void Show(DotWorkspaceState state, bool preserveFields, bool busy = false)
    {
        var settings = state.Settings;
        _busy = busy;
        var identity = DotWorkspaceRules.DraftIdentity(state);
        if (_loadedIdentity != identity || _verified != state.ConnectionVerified)
            _resultMessage = null;
        _loadedIdentity = identity;
        _verified = state.ConnectionVerified;
        var connection = !settings.Enabled ? "NotConnected" : _verified ? "ConnectionVerified" : "ConnectionUnverified";
        _connectionStatus.Content = DotUi.Tag(DotUi.Text(connection), _verified ? "success" : "muted");
        if (!preserveFields || settings != _loaded)
        {
            _loaded = settings;
            _resultMessage = null;
            _loading = true;
            try
            {
                _mailbox = DotMailboxConfiguration.Load(settings);
                _sender.Text = settings.Sender;
                _recipient.Text = settings.Recipient;
                _providerChoice.SelectedIndex = ProviderIndex(_mailbox);
                ApplyEndpoints();
                _password.Text = "";
                _passwordCleared.IsVisible = false;
            }
            finally
            {
                _loading = false;
            }
        }
        Refresh();
    }

    internal void Status(string message)
    {
        _resultMessage = message;
        Refresh();
    }

    private static void ObserveText(TextBox input, Action changed)
    {
        input.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty)
                changed();
        };
    }

    private static Control Field(string key, TextBox input)
    {
        var label = DotUi.Label(key, "small muted");
        input.FontSize = 12.5;
        input[!TextBox.BackgroundProperty] = new DynamicResourceExtension("ParleyCardBrush");
        AutomationProperties.SetName(input, label.Text);
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { Spacing = 5, Children = { label, input } };
    }

    private static Control ServerFields((string Key, TextBox Input) host, (string Key, TextBox Input) port)
    {
        var server = Field(host.Key, host.Input);
        var number = Field(port.Key, port.Input);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,136"), ColumnSpacing = 10, Children = { server, number } };
        Grid.SetColumn(number, 1);
        return grid;
    }

    private void SenderChanged()
    {
        if (_loading)
            return;
        _resultMessage = null;
        ClearPassword();
        _mailbox = _mailbox.WithSender(_sender.Text ?? "");
        UpdateEndpoints();
        Refresh();
    }

    private static int ProviderIndex(DotMailboxConfiguration configuration)
    {
        if (configuration.AutoProvider)
            return 0;
        for (var index = 0; index < DotMailboxPresets.All.Count; index++)
        {
            if (DotMailboxPresets.All[index].Id == configuration.ProviderId)
                return index + 1;
        }
        return DotMailboxPresets.All.Count + 1;
    }

    private void ProviderChanged()
    {
        if (_loading || _providerChoice.SelectedIndex < 0)
            return;
        _resultMessage = null;
        ClearPassword();
        var index = _providerChoice.SelectedIndex - 1;
        var preset = index >= 0 && index < DotMailboxPresets.All.Count ? DotMailboxPresets.All[index] : null;
        _mailbox = _mailbox.WithProvider(preset?.Id, automatic: index < 0);
        UpdateEndpoints();
        Refresh();
    }

    private void AdvancedChanged()
    {
        if (_loading)
            return;
        _resultMessage = null;
        ClearPassword();
        _mailbox = _mailbox.WithManual(_advancedToggle.IsChecked == true);
        UpdateEndpoints();
        Refresh();
    }

    private void EndpointsChanged()
    {
        if (_loading)
            return;
        _resultMessage = null;
        ClearPassword();
        var fields = new DotMailboxFields(_smtp.Text ?? "", _smtpPort.Text ?? "", _imap.Text ?? "", _imapPort.Text ?? "");
        _mailbox = _mailbox.WithFields(fields);
        Refresh();
    }

    private void UpdateEndpoints()
    {
        _loading = true;
        try { ApplyEndpoints(); }
        finally { _loading = false; }
    }

    private void ApplyEndpoints()
    {
        var fields = _mailbox.Fields;
        _smtp.Text = fields.SmtpHost;
        _smtpPort.Text = fields.SmtpPort;
        _imap.Text = fields.ImapHost;
        _imapPort.Text = fields.ImapPort;
        _advancedToggle.IsChecked = _mailbox.ManualOverride;
    }

    private void ClearPassword()
    {
        if (string.IsNullOrEmpty(_password.Text))
            return;
        _clearingPassword = true;
        try { _password.Text = ""; }
        finally { _clearingPassword = false; }
        _passwordCleared.IsVisible = true;
    }

    private bool IsDirty()
    {
        var draft = _mailbox.Build(_recipient.Text ?? "", _loaded);
        return draft is null || !string.Equals(draft.Sender, _loaded.Sender, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(draft.Recipient, _loaded.Recipient, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(draft.CredentialReference, _loaded.CredentialReference, StringComparison.Ordinal) || !string.IsNullOrEmpty(_password.Text);
    }

    private void Refresh()
    {
        if (_loading)
            return;
        var preset = _mailbox.Preset;
        _advancedToggle.IsVisible = preset is not null;
        _advanced.IsVisible = _mailbox.ShowAdvanced;
        _providerHelp.IsVisible = _passwordInstructions.IsVisible = preset is not null;
        _passwordInstructions.Text = preset is null ? "" : DotUi.Text(preset.HelpKey);
        _provider.Text = preset is not null
            ? $"{preset.Name} · {DotUi.Text(_mailbox.ManualOverride ? "ProviderManualHint" : "ProviderPresetHint")}"
            : DotUi.Text(string.IsNullOrWhiteSpace(_mailbox.Sender) ? "MailProviderHint" : "CustomProviderHint");
        var dirty = IsDirty();
        var needsSave = !_loaded.Enabled || dirty;
        var draft = _mailbox.Build(_recipient.Text ?? "", _loaded);
        var problem = Validation(draft);
        _connectionStatus.IsVisible = !dirty && problem is null;
        _save.IsVisible = needsSave;
        _test.IsVisible = !needsSave;
        _save.IsEnabled = !_busy && needsSave && problem is null;
        _test.IsEnabled = !_busy && !needsSave && problem is null;
        _disconnect.IsVisible = _loaded.Enabled;
        _disconnect.IsEnabled = !_busy && _loaded.Enabled && !dirty;
        _status.Text = _busy ? DotUi.Text("MailConnectionBusy") : _resultMessage ??
            (problem is not null ? DotUi.Text(problem) : needsSave ? DotUi.Text("MailSaveAndTestReady") :
            _verified ? DotUi.Text("ConnectionVerified") : DotUi.Text("ConnectionUnverified"));
    }

    private string? Validation(DotConnectionSettings? draft)
    {
        if (!DotMailIdentity.TryMailbox(_mailbox.Sender, out var sender))
            return "MailSenderRequired";
        if (!DotMailIdentity.TryMailbox(_recipient.Text, out var recipient))
            return "MailRecipientRequired";
        if (string.Equals(sender.Address, recipient.Address, StringComparison.OrdinalIgnoreCase))
            return "MailAddressesDistinct";
        if (string.IsNullOrWhiteSpace(_mailbox.Fields.SmtpHost) || string.IsNullOrWhiteSpace(_mailbox.Fields.ImapHost))
            return "MailServersRequired";
        if (draft is null)
            return "InvalidPorts";
        if (!DotMailIdentity.IsValid(draft))
            return "MailInvalidConfiguration";
        if (string.IsNullOrEmpty(_password.Text) && !string.Equals(draft.CredentialReference, _loaded.CredentialReference, StringComparison.Ordinal))
            return "MailPasswordRequired";
        return null;
    }

    private async Task OpenProviderHelpAsync()
    {
        if (_mailbox.Preset is not { } preset || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var help = new Uri(preset.Help);
        try
        {
            if (!await top.Launcher.LaunchUriAsync(help))
                Status(DotUi.Text("ProviderHelpUnavailable"));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
        {
            Status(DotUi.Text("ProviderHelpUnavailable"));
        }
    }

    private void Save()
    {
        if (_busy || (_loaded.Enabled && !IsDirty()))
            return;
        var settings = _mailbox.Build(_recipient.Text ?? "", _loaded);
        if (Validation(settings) is { } problem)
        {
            Status(DotUi.Text(problem));
            return;
        }
        if (settings is null)
            return;
        var secret = _password.Text ?? "";
        _password.Text = "";
        SaveRequested?.Invoke(settings, secret);
    }
}
