using Avalonia.Controls;
using Parley.Core.Claude;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Settings;

internal sealed class ClaudeConnectionEditor : StackPanel
{
    private readonly ClaudeAuthProfile _initial;
    private readonly Dictionary<string, TextBox> _fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBox> _secrets = new(StringComparer.Ordinal);
    private ClaudeAuthMethod? _method;
    private ComboBox? _bedrock;
    private CheckBox? _entra;

    internal ClaudeConnectionEditor(ClaudeAuthProfile? initial)
    {
        _initial = initial ?? new ClaudeAuthProfile();
        Spacing = 12;
    }

    internal void Show(ClaudeAuthMethod method)
    {
        if (_method == method)
        {
            return;
        }

        _method = method;
        _fields.Clear();
        _secrets.Clear();
        Children.Clear();
        _bedrock = null;
        _entra = null;
        switch (method)
        {
            case ClaudeAuthMethod.Subscription or ClaudeAuthMethod.Console or ClaudeAuthMethod.Sso:
                AddField("LoginEmail", _initial.LoginEmail);
                break;
            case ClaudeAuthMethod.Gateway:
                var gateway = AddField("GatewayUrl", _initial.BaseUrl);
                AddSecret("authToken", "GatewayToken");
                AddSecret("customHeaders", "GatewayHeaders");
                AddGatewayPresets(gateway);
                break;
            case ClaudeAuthMethod.ApiKeyHelper:
                AddField("ApiKeyHelper", _initial.ApiKeyHelper);
                break;
            case ClaudeAuthMethod.Bedrock:
                AddBedrock();
                break;
            case ClaudeAuthMethod.Vertex:
                AddField("VertexRegion", _initial.VertexRegion);
                AddField("VertexProjectId", _initial.VertexProjectId);
                AddField("GoogleCredentials", _initial.GoogleCredentialsPath);
                break;
            case ClaudeAuthMethod.Foundry:
                AddField("FoundryResource", _initial.FoundryResource);
                AddField("FoundryBaseUrl", _initial.FoundryBaseUrl);
                var entra = new CheckBox { Content = UiText.Get("FoundryEntra"), IsChecked = _initial.FoundryUseEntraId };
                _entra = entra;
                Children.Add(entra);
                var key = AddSecret("foundryApiKey", "ApiKey");
                key.IsVisible = entra.IsChecked != true;
                entra.IsCheckedChanged += (_, _) => key.IsVisible = entra.IsChecked != true;
                break;
            case ClaudeAuthMethod.AnthropicProfile:
                AddField("AnthropicProfile", _initial.AnthropicProfile);
                break;
        }
    }

    internal (ClaudeAuthProfile? Profile, IReadOnlyDictionary<string, string> Secrets) Read(ClaudeAuthMethod method)
    {
        var secrets = _secrets.Where(pair => pair.Value.IsVisible && !string.IsNullOrWhiteSpace(pair.Value.Text))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Text!.Trim(), StringComparer.Ordinal);
        var profile = method switch
        {
            ClaudeAuthMethod.Subscription or ClaudeAuthMethod.Console or ClaudeAuthMethod.Sso =>
                new ClaudeAuthProfile { LoginEmail = Value("LoginEmail") },
            ClaudeAuthMethod.Gateway => new ClaudeAuthProfile { BaseUrl = Required("GatewayUrl") },
            ClaudeAuthMethod.ApiKeyHelper => new ClaudeAuthProfile { ApiKeyHelper = Required("ApiKeyHelper") },
            ClaudeAuthMethod.Bedrock => new ClaudeAuthProfile
            {
                AwsRegion = Required("AwsRegion"), BedrockBaseUrl = Value("BedrockBaseUrl"),
                BedrockCredentials = (ClaudeBedrockCredentials)(_bedrock?.SelectedIndex ?? 0), AwsProfile = Value("AwsProfile")
            },
            ClaudeAuthMethod.Vertex => new ClaudeAuthProfile
            {
                VertexRegion = Required("VertexRegion"), VertexProjectId = Required("VertexProjectId"),
                GoogleCredentialsPath = Value("GoogleCredentials")
            },
            ClaudeAuthMethod.Foundry when Value("FoundryResource") is not null || Value("FoundryBaseUrl") is not null => new ClaudeAuthProfile
            {
                FoundryResource = Value("FoundryResource"), FoundryBaseUrl = Value("FoundryBaseUrl"),
                FoundryUseEntraId = _entra?.IsChecked == true
            },
            ClaudeAuthMethod.Foundry => throw new ArgumentException(UiText.Get("FoundryConfigurationRequired")),
            ClaudeAuthMethod.AnthropicProfile => new ClaudeAuthProfile { AnthropicProfile = Required("AnthropicProfile") },
            _ => null
        };
        foreach (var input in _secrets.Values)
        {
            input.Text = null;
        }

        return (profile is null ? null : profile with { Method = method }, secrets);
    }

    private void AddBedrock()
    {
        AddField("AwsRegion", _initial.AwsRegion);
        AddField("BedrockBaseUrl", _initial.BedrockBaseUrl);
        var credentials = Enum.GetValues<ClaudeBedrockCredentials>();
        var picker = new ComboBox
        {
            ItemsSource = credentials.Select(value => UiText.Get("Bedrock" + value)).ToArray(),
            SelectedIndex = (int)_initial.BedrockCredentials
        };
        _bedrock = picker;
        Children.Add(picker);
        var awsProfile = AddField("AwsProfile", _initial.AwsProfile);
        var id = AddSecret("awsAccessKeyId", "AwsAccessKeyId");
        var key = AddSecret("awsSecretAccessKey", "AwsSecretAccessKey");
        var session = AddSecret("awsSessionToken", "AwsSessionToken");
        var token = AddSecret("bedrockBearerToken", "BedrockBearerToken");
        void Refresh()
        {
            var source = (ClaudeBedrockCredentials)picker.SelectedIndex;
            awsProfile.IsVisible = source == ClaudeBedrockCredentials.Profile;
            id.IsVisible = key.IsVisible = session.IsVisible = source == ClaudeBedrockCredentials.AccessKeys;
            token.IsVisible = source == ClaudeBedrockCredentials.BearerToken;
        }

        picker.SelectionChanged += (_, _) => Refresh();
        Refresh();
    }

    private void AddGatewayPresets(TextBox gateway)
    {
        (string Label, string Url)[] presets = [("GatewayPresetOllama", "http://localhost:11434"), ("GatewayPresetLmStudio", "http://localhost:1234")];
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        for (var index = 0; index < presets.Length; index++)
        {
            var preset = presets[index];
            var button = new Button { Content = UiText.Get(preset.Label) };
            button.Classes.Add("small");
            button.Click += (_, _) => gateway.Text = preset.Url;
            row.Children.Add(button);
        }

        Children.Add(row);
    }

    private TextBox AddField(string key, string? value)
    {
        var input = new TextBox { Text = value, PlaceholderText = UiText.Get(key) };
        _fields.Add(key, input);
        Children.Add(Labeled(key, input));
        return input;
    }

    private TextBox AddSecret(string key, string label)
    {
        var input = new TextBox { PlaceholderText = UiText.Get("SecretPlaceholder"), PasswordChar = '●' };
        _secrets.Add(key, input);
        Children.Add(Labeled(label, input));
        return input;
    }

    private static StackPanel Labeled(string label, TextBox input)
    {
        var title = new TextBlock { Text = UiText.Get(label) };
        title.Classes.Add("label");
        var field = new StackPanel { Spacing = 4, Children = { title, input } };
        input.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty)
            {
                field.IsVisible = input.IsVisible;
            }
        };
        return field;
    }

    private string? Value(string key) => _fields.GetValueOrDefault(key)?.Text?.Trim() is { Length: > 0 } value ? value : null;

    private string Required(string key) => Value(key) ?? throw new ArgumentException(UiText.Format("MissingProfileField", UiText.Get(key)));
}
