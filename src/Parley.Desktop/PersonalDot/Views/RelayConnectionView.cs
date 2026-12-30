using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Parley.Desktop.PersonalDot.Relay;

namespace Parley.Desktop.PersonalDot.Views;

internal sealed class RelayConnectionView : UserControl
{
    private readonly TextBox _endpoint = new() { PlaceholderText = "https://relay.example/v1/" };
    private readonly TextBox _secret = new() { PasswordChar = '●' };
    private readonly ComboBox _method = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _status = DotUi.Body("", "muted small");
    private readonly Button _save = DotUi.Button("SaveAndTestConnection", "primary");
    private readonly Button _test = DotUi.Button("TestConnection", "compact");
    private readonly Button _disconnect = DotUi.Button("Disconnect", "compact");
    private DotConnectionSettings _settings = new();
    private string _identity = "";
    private bool _busy;
    private bool _loading;
    private bool _verified;
    private string? _explicitStatus;
    private (string Endpoint, bool Site)? _credentialScope;

    internal event Action<DotConnectionSettings, string>? SaveRequested;
    internal event Action<string>? TestRequested;
    internal event Action? DisconnectRequested;
    internal event Action? BackRequested;

    internal RelayConnectionView()
    {
        var back = DotUi.Button("Back", "quiet compact");
        back.Click += (_, _) => BackRequested?.Invoke();
        var fields = new StackPanel { Spacing = 12, Children = { DotUi.Label("RelaySettingsTitle", "heading"),
            Field("RelayEndpoint", _endpoint), new StackPanel { Spacing = 5, Children = { DotUi.Label("RelayConnectionMethod", "small muted"), _method } }, Field("RelayCredential", _secret), DotUi.Label("RelayCredentialHelp", "muted small"),
            DotUi.Label("RelayTrustHelp", "muted small") } };
        _secret.PlaceholderText = DotUi.Text("RelayCredentialPlaceholder");
        _method.ItemsSource = new[] { DotUi.Text("RelayStandardBearer"), DotUi.Text("RelayPrivateSite") };
        _method.SelectedIndex = 0;
        AutomationProperties.SetName(_method, DotUi.Text("RelayConnectionMethod"));
        var body = new StackPanel { Margin = new Thickness(16, 28, 16, 16), MaxWidth = 690, Spacing = 8, Children =
        { DotUi.Row(DotUi.Label("SettingsTitle", "title"), back), DotUi.Label("RelaySettingsHelp", "muted"), DotUi.Card(fields) } };
        var footer = new Border { Padding = new Thickness(16, 10), BorderThickness = new Thickness(0, 1, 0, 0), Child =
            new StackPanel { MaxWidth = 690, Spacing = 7, Children = { _status, new WrapPanel { Children = { _save, _test, _disconnect } } } } };
        footer[!Border.BorderBrushProperty] = new DynamicResourceExtension("ParleyBorderBrush");
        _save.Margin = _test.Margin = _disconnect.Margin = new Thickness(0, 0, 8, 6);
        var page = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, footer } };
        Grid.SetRow(footer, 1);
        Content = page;
        _endpoint.PropertyChanged += (_, args) =>
        {
            if (args.Property != TextBox.TextProperty) return;
            if (!_loading) { _credentialScope = null; _secret.Text = ""; _explicitStatus = null; _status.Text = ""; }
            Refresh();
        };
        _method.PropertyChanged += (_, args) =>
        {
            if (args.Property != SelectingItemsControl.SelectedIndexProperty) return;
            if (!_loading) { _credentialScope = null; _secret.Text = ""; _explicitStatus = null; _status.Text = ""; }
            Refresh();
        };
        _secret.PropertyChanged += (_, args) =>
        {
            if (args.Property != TextBox.TextProperty) return;
            _credentialScope = !_loading && !string.IsNullOrWhiteSpace(_secret.Text) ? Scope() : null;
            if (!_loading) _explicitStatus = null;
            Refresh();
        };
        _save.Click += (_, _) =>
        {
            var scope = Scope();
            if (_busy || !RelayWorkspaceService.ValidEndpoint(scope.Endpoint) || scope != _credentialScope ||
                _secret.Text is not { Length: > 0 } credential) return;
            var settings = new DotConnectionSettings { RelayEndpoint = scope.Endpoint, RelaySiteAuthorization = scope.Site, Enabled = true };
            _secret.Text = "";
            SaveRequested?.Invoke(settings, credential);
        };
        _test.Click += (_, _) => { if (_test.IsEnabled) TestRequested?.Invoke(_identity); };
        _disconnect.Click += (_, _) => { if (_disconnect.IsEnabled) DisconnectRequested?.Invoke(); };
        Refresh();
    }

    private static Control Field(string key, TextBox input)
    {
        AutomationProperties.SetName(input, DotUi.Text(key));
        return new StackPanel { Spacing = 5, Children = { DotUi.Label(key, "small muted"), input } };
    }

    internal void Show(DotWorkspaceState state, bool preserveFields, bool busy = false)
    {
        _busy = busy;
        var identity = DotWorkspaceRules.DraftIdentity(state);
        if (_identity != identity || _verified != state.ConnectionVerified) { _explicitStatus = null; _status.Text = ""; }
        _verified = state.ConnectionVerified;
        _identity = identity;
        if (!preserveFields || _settings != state.Settings)
        {
            _loading = true;
            _settings = state.Settings;
            _endpoint.Text = _settings.RelayEndpoint;
            _method.SelectedIndex = _settings.RelaySiteAuthorization ? 1 : 0;
            _secret.Text = "";
            _credentialScope = null;
            _explicitStatus = null;
            _status.Text = "";
            _loading = false;
        }
        Refresh();
    }

    internal void Status(string text) { _explicitStatus = text; Refresh(); }
    private (string Endpoint, bool Site) Scope() => (_endpoint.Text?.Trim() ?? "", _method.SelectedIndex == 1);
    private void Refresh()
    {
        var scope = Scope();
        var hasSecret = !string.IsNullOrWhiteSpace(_secret.Text);
        _save.IsEnabled = !_busy && RelayWorkspaceService.ValidEndpoint(scope.Endpoint) && hasSecret && _credentialScope == scope;
        _test.IsEnabled = !_busy && _settings.Enabled && _settings.RelayEndpoint == scope.Endpoint && _settings.RelaySiteAuthorization == scope.Site && !hasSecret;
        _disconnect.IsEnabled = !_busy && _settings.Enabled;
        _endpoint.IsEnabled = _secret.IsEnabled = _method.IsEnabled = !_busy;
        var current = _settings.RelayEndpoint == scope.Endpoint && _settings.RelaySiteAuthorization == scope.Site && !hasSecret;
        _status.Text = !current ? DotUi.Text("RelayUnsavedSettings") : _explicitStatus ?? DotUi.Text(_verified ? "RelayReachable" : "ConnectionUnverified");
    }
}
