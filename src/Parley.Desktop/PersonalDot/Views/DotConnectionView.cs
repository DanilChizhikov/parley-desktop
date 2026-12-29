using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotConnectionView : ScrollViewer
{
    private readonly TextBox _sender = new();
    private readonly TextBox _recipient = new();
    private readonly TextBox _user = new();
    private readonly TextBox _smtp = new();
    private readonly TextBox _smtpPort = new();
    private readonly TextBox _imap = new();
    private readonly TextBox _imapPort = new();
    private readonly TextBox _password = new() { PasswordChar = '●' };
    private readonly TextBlock _status = DotUi.Body("", "muted small");
    private readonly Button _save = DotUi.Button("SaveConnection", "primary");
    private readonly Button _test = DotUi.Button("TestConnection", "compact");
    private readonly Button _disconnect = DotUi.Button("Disconnect", "compact");
    private DotConnectionSettings _loaded = new();

    internal event Action<DotConnectionSettings, string>? SaveRequested;
    internal event Action? TestRequested;
    internal event Action? DisconnectRequested;
    internal event Action? BackRequested;

    internal DotConnectionView()
    {
        var title = DotUi.Label("ConnectionSettings", "title");
        var back = DotUi.Button("Back", "quiet compact");
        back.Click += (_, _) => BackRequested?.Invoke();
        var heading = DotUi.Row(title, back);
        var description = DotUi.Body(DotUi.Text("ConnectionHelp"), "muted");
        var notice = DotUi.Card(DotUi.Body(DotUi.Text("MailTrustHelp"), "info small"));
        var fields = new StackPanel { Spacing = 10, Children =
        {
            Field("Sender", _sender), Field("Recipient", _recipient), Field("UserName", _user),
            Field("SmtpHost", _smtp), Field("SmtpPort", _smtpPort),
            Field("ImapHost", _imap), Field("ImapPort", _imapPort),
            Field("Password", _password),
            DotUi.Body(DotUi.Text("PasswordHelp"), "muted small")
        }};
        var actions = new WrapPanel { Children = { _save, _test, _disconnect } };
        var body = new StackPanel { Margin = new Thickness(28), MaxWidth = 610, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 14, Children =
        {
            heading, description, notice, fields, actions, _status
        }};
        Content = body;
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        _save.Click += (_, _) => Save();
        _test.Click += (_, _) => TestRequested?.Invoke();
        _disconnect.Click += (_, _) => DisconnectRequested?.Invoke();
    }

    internal void Show(DotWorkspaceState state, bool preserveFields)
    {
        var settings = state.Settings;
        if (!preserveFields || settings != _loaded)
        {
            _loaded = settings;
            _sender.Text = settings.Sender;
            _recipient.Text = settings.Recipient;
            _user.Text = settings.UserName;
            _smtp.Text = settings.SmtpHost;
            _smtpPort.Text = settings.SmtpPort.ToString();
            _imap.Text = settings.ImapHost;
            _imapPort.Text = settings.ImapPort.ToString();
            _password.Text = "";
        }
        _status.Text = state.ConnectionVerified ? DotUi.Text("ConnectionVerified") :
            settings.Enabled ? DotUi.Text("ConnectionUnverified") : DotUi.Text("NotConnected");
        _disconnect.IsEnabled = settings.Enabled;
        _test.IsEnabled = settings.Enabled;
    }

    internal void Status(string message) => _status.Text = message;

    private static Control Field(string key, TextBox input)
    {
        var label = DotUi.Label(key, "label");
        AutomationProperties.SetName(input, label.Text);
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { Spacing = 5, Children = { label, input } };
    }

    private void Save()
    {
        if (!int.TryParse(_smtpPort.Text, out var smtpPort) || smtpPort is not (465 or 587) ||
            !int.TryParse(_imapPort.Text, out var imapPort) || imapPort is not (993 or 143))
        {
            Status(DotUi.Text("InvalidPorts"));
            return;
        }
        var settings = new DotConnectionSettings
        {
            Sender = _sender.Text?.Trim() ?? "", Recipient = _recipient.Text?.Trim() ?? "",
            UserName = string.IsNullOrWhiteSpace(_user.Text) ? _sender.Text?.Trim() ?? "" : _user.Text.Trim(), SmtpHost = _smtp.Text?.Trim() ?? "",
            SmtpPort = smtpPort, ImapHost = _imap.Text?.Trim() ?? "", ImapPort = imapPort,
            Enabled = true,
        };
        var secret = _password.Text ?? "";
        _password.Text = "";
        SaveRequested?.Invoke(settings, secret);
    }
}
