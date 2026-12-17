using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Parley.Core;
using Parley.Core.Claude;
using Parley.Desktop.Properties;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class BackendSettingsEditor : UserControl
{
    private static readonly BackendKind[] Kinds = [BackendKind.Claude, BackendKind.Codex, BackendKind.OpenAi];
    private static readonly ClaudeAuthMethod[] ClaudeMethods = Enum.GetValues<ClaudeAuthMethod>();
    private static readonly (string Name, string? Url)[] LocalPresets =
    [
        ("LM Studio", "http://localhost:1234/v1"), ("Ollama", "http://localhost:11434/v1"),
        ("llama.cpp", "http://localhost:8080/v1"), ("vLLM", "http://localhost:8000/v1"), (string.Empty, null)
    ];

    private readonly BackendSettings _settings;
    private readonly BackendProfile _profile;
    private readonly string _scope;
    private readonly BackendFactory _backend;
    private readonly IProcessRunner _processes;
    private readonly string _workingDirectory;
    private readonly ClaudeConnectionEditor _claudeConnection;
    internal Button SaveButton { get; } = new() { Classes = { "primary" } };

    private bool _saving;
    private bool _temperatureChanged;

    internal event Func<BackendProfile, Task>? Saved;

    internal BackendSettingsEditor(BackendSettings settings, BackendProfile profile,
        (string Scope, BackendFactory Backend, IProcessRunner Processes, string WorkingDirectory) host)
    {
        _settings = settings;
        _profile = profile;
        _scope = host.Scope;
        _backend = host.Backend;
        _processes = host.Processes;
        _workingDirectory = host.WorkingDirectory;
        InitializeComponent();
        _claudeConnection = new ClaudeConnectionEditor(profile.ClaudeConnection);
        ClaudeConnectionHost.Content = _claudeConnection;
        ProfileName.Text = profile.Name;
        ProfileName.PlaceholderText = BackendName(profile.Kind == BackendKind.None ? BackendKind.Claude : profile.Kind);
        ProfileNameLabel.Text = UiText.Get("ProfileName");
        BackendLabel.Text = UiText.Get("BackendLabel");
        ExecutableLabel.Text = UiText.Get("ExecutablePath");
        ClaudeAuthLabel.Text = UiText.Get("ClaudeAuthLabel");
        AdvancedOptions.Header = UiText.Get("AdvancedOptions");
        ConfigDirectoryLabel.Text = UiText.Get("ConfigDirectory");
        ExtraArgumentsLabel.Text = UiText.Get("ExtraArguments");
        ExtraArgumentsHint.Text = UiText.Get("ExtraArgumentsHint");
        ExtraArgumentsInput.Text = profile.ExtraArguments;
        ExtraArgumentsInput.PlaceholderText = "--add-dir ../shared --debug";
        ApiPresetLabel.Text = UiText.Get("ApiPreset");
        EndpointLabel.Text = UiText.Get("ApiEndpoint");
        EndpointHint.Text = UiText.Get("ApiEndpointHelp");
        ModelLabel.Text = UiText.Get("ModelLabel");
        ContextWindowLabel.Text = UiText.Get("ContextWindow");
        MaxTokensLabel.Text = UiText.Get("MaxOutputTokens");
        MaxCallsLabel.Text = UiText.Get("MaxModelCalls");
        MaxTokensInput.Text = profile.MaxOutputTokens?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MaxTokensInput.PlaceholderText = UiText.Get("DefaultValue");
        MaxCallsInput.Text = profile.MaxModelCalls?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        MaxCallsInput.PlaceholderText = UiText.Get("DefaultValue");
        TemperatureLabel.Text = UiText.Get("Temperature");
        TemperatureInput.Value = profile.Temperature ?? 0.7;
        TemperatureValue.Text = profile.Temperature is null ? UiText.Get("DefaultValue") : TemperatureInput.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        TemperatureInput.ValueChanged += (_, _) =>
        {
            _temperatureChanged = true;
            TemperatureValue.Text = TemperatureInput.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        };
        BackendPicker.ItemsSource = Kinds.Select(BackendName).ToArray();
        BackendPicker.SelectedIndex = Array.IndexOf(Kinds, profile.Kind);
        BackendPicker.IsEnabled = profile.Kind == BackendKind.None;
        if (BackendPicker.SelectedIndex < 0)
        {
            BackendPicker.SelectedIndex = 0;
        }

        Executable.Text = profile.Executable;
        Executable.PlaceholderText = UiText.Get("DetectedAutomatically");
        ConfigDirectoryInput.Text = profile.ConfigDirectory;
        ConfigDirectoryInput.PlaceholderText = UiText.Get("ConfigDirectory");
        ClaudeAuthPicker.ItemsSource = ClaudeMethods.Select(method => UiText.Get("ClaudeAuth" + method)).ToArray();
        ClaudeAuthPicker.SelectedIndex = Math.Max(0, Array.IndexOf(ClaudeMethods, profile.ClaudeAuthentication));
        EndpointInput.Text = profile.Endpoint ?? LocalPresets[0].Url;
        EndpointInput.PlaceholderText = "http://localhost:1234/v1";
        ModelInput.Text = profile.Model;
        ModelInput.PlaceholderText = UiText.Get("OptionalModel");
        ContextWindowInput.Text = profile.ContextWindow.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ContextWindowInput.PlaceholderText = "8192";
        VisionLabel.Text = UiText.Get("VisionOption");
        AutomationProperties.SetName(VisionOption, VisionLabel.Text);
        VisionOption.IsChecked = profile.Vision;
        TextToolCallsLabel.Text = UiText.Get("TextToolCallsOption");
        TextToolCallsHint.Text = UiText.Get("TextToolCallsHint");
        AutomationProperties.SetName(TextToolCallsOption, TextToolCallsLabel.Text);
        TextToolCallsOption.IsChecked = profile.TextToolCalls;
        KeyInput.PlaceholderText = UiText.Get("ApiKeyPlaceholder");
        RemoveKey.Content = UiText.Get("RemoveKey");
        SaveButton.Content = UiText.Get("Save");
        BindDiagnostics();
        BindAccountButton(AccountStatusButton, ProviderAccountAction.Status);
        BindAccountButton(AccountLoginButton, ProviderAccountAction.Login);
        BindAccountButton(AccountDeviceButton, ProviderAccountAction.DeviceLogin);
        BindAccountButton(AccountTokenButton, ProviderAccountAction.SetupToken);
        BindAccountButton(AccountLogoutButton, ProviderAccountAction.Logout);
        BackendPicker.SelectionChanged += (_, _) => Render();
        EndpointInput.TextChanged += (_, _) => Render();
        ClaudeAuthPicker.SelectionChanged += (_, _) => Render();
        SaveButton.Click += SaveAsync;
        Render();
    }

    internal static string BackendName(BackendKind kind) => UiText.Get("Backend" + kind);

    private void BindDiagnostics()
    {
        DetectCliButton.Content = UiText.Get("DetectCli");
        TestConnectionButton.Content = UiText.Get("TestConnection");
        AvailableModels.PlaceholderText = UiText.Get("ChooseModel");
        AutomationProperties.SetName(AvailableModels, AvailableModels.PlaceholderText);
        AutomationProperties.SetName(ApiPresets, ApiPresetLabel.Text);
        for (var index = 0; index < LocalPresets.Length; index++)
        {
            var preset = LocalPresets[index];
            var button = new ToggleButton
            {
                Content = preset.Url is null ? UiText.Get("CustomEndpoint") : preset.Name,
                Classes = { "quiet", "settings-preset" }
            };
            button.Click += (_, _) =>
            {
                if (preset.Url is not null)
                {
                    EndpointInput.Text = preset.Url;
                }

                UpdateApiPreset(preset.Url is null);
            };
            ApiPresets.Children.Add(button);
        }

        UpdateApiPreset();
        EndpointInput.TextChanged += (_, _) =>
        {
            UpdateApiPreset();
            AvailableModels.IsVisible = false;
            EndpointStatus.IsVisible = false;
        };
        AvailableModels.SelectionChanged += (_, _) =>
        {
            if (AvailableModels.SelectedItem is string model)
            {
                ModelInput.Text = model;
            }
        };
        DetectCliButton.Click += async (_, _) =>
        {
            var kind = Kinds[BackendPicker.SelectedIndex];
            DetectCliButton.IsEnabled = false;
            CliStatus.Text = UiText.Get("CheckingProvider");
            CliStatus.IsVisible = true;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var command = BackendFactory.Id(kind);
                var executable = CliLocator.Find(Executable.Text, command);
                var version = await _backend.ReadCliVersionAsync(executable, _workingDirectory, timeout.Token);
                Executable.Text = executable;
                CliStatus.Text = version;
            }
            catch (Exception)
            {
                CliStatus.Text = UiText.Get("CliDetectionFailed");
            }
            finally
            {
                DetectCliButton.IsEnabled = true;
            }
        };
        TestConnectionButton.Click += async (_, _) => await ProbeEndpointAsync();
    }

    private void UpdateApiPreset(bool custom = false)
    {
        var match = custom ? -1 : Array.FindIndex(LocalPresets, preset => preset.Url == EndpointInput.Text);
        var selected = match < 0 ? LocalPresets.Length - 1 : match;
        for (var index = 0; index < ApiPresets.Children.Count; index++)
        {
            ((ToggleButton)ApiPresets.Children[index]).IsChecked = index == selected;
        }
    }

    private void BindAccountButton(Button button, ProviderAccountAction action)
    {
        var title = UiText.Get("Account" + action);
        button.Content = title;
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner)
            {
                return;
            }

            Error.IsVisible = false;
            var folder = ConfigDirectoryInput.Text?.Trim();
            if (!string.IsNullOrEmpty(folder) && !Path.IsPathFullyQualified(folder))
            {
                Error.Text = UiText.Get("ConfigDirectoryInvalid");
                Error.IsVisible = true;
                return;
            }

            var kind = Kinds[BackendPicker.SelectedIndex];
            var method = ClaudeMethods[ClaudeAuthPicker.SelectedIndex];
            var profile = _profile with { Kind = kind, Executable = Executable.Text?.Trim(), ConfigDirectory = folder, ClaudeAuthentication = method };
            if (kind == BackendKind.Claude)
            {
                try
                {
                    var connection = _claudeConnection.Read(method).Profile;
                    profile = profile with { ClaudeConnection = connection, SecretReference = method == _profile.ClaudeAuthentication ? _profile.SecretReference : null };
                }
                catch (ArgumentException)
                {
                    Error.Text = UiText.Get("CliAccountFailed");
                    Error.IsVisible = true;
                    return;
                }
            }

            if (action == ProviderAccountAction.Logout)
            {
                var body = UiText.Get("AccountLogoutConfirm");
                var confirmed = await ChoiceDialog.ShowAsync(owner, (title, body), title, UiText.Get("CancelAction"));
                if (confirmed != 0)
                {
                    return;
                }
            }

            var account = (profile, _workingDirectory, action);
            var dialog = new CliAccountDialog(_processes, (title, action), (host, token) => _backend.RunProviderAccountAsync(account, host, token));
            await dialog.ShowDialog(owner);
        };
    }

    private async Task ProbeEndpointAsync()
    {
        var endpoint = BackendProfile.ParseEndpoint(EndpointInput.Text);
        var captured = EndpointInput.Text;
        var configured = endpoint is not null && HasReference(endpoint) && RemoveKey.IsChecked != true ? _profile.SecretReference : null;
        var profile = _profile with { Kind = BackendKind.OpenAi, Endpoint = captured, SecretReference = configured };
        var key = KeyInput.Text is { Length: > 0 } typed ? typed : null;
        TestConnectionButton.IsEnabled = false;
        EndpointStatus.Classes.Remove("success");
        EndpointStatus.Text = UiText.Get("CheckingProvider");
        EndpointStatus.IsVisible = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var catalog = await _backend.ReadLocalModelsAsync(profile, key, timeout.Token);
            if (EndpointInput.Text != captured)
            {
                return;
            }

            var models = catalog.Models.Select(model => model.Id).ToArray();
            AvailableModels.ItemsSource = models;
            AvailableModels.SelectedItem = ModelInput.Text;
            AvailableModels.IsVisible = models.Length > 0;
            EndpointStatus.Classes.Add("success");
            EndpointStatus.Text = UiText.Format("ModelConnectionResult", models.Length);
        }
        catch (Exception)
        {
            if (EndpointInput.Text == captured)
            {
                EndpointStatus.Text = UiText.Get("ModelConnectionFailed");
            }
        }
        finally
        {
            TestConnectionButton.IsEnabled = true;
        }
    }

    private void Render()
    {
        var kind = Kinds[BackendPicker.SelectedIndex];
        ApiOptions.IsVisible = kind == BackendKind.OpenAi;
        CliOptions.IsVisible = kind != BackendKind.OpenAi;
        ClaudeAuthField.IsVisible = kind == BackendKind.Claude;
        ExtraArgumentsField.IsVisible = kind == BackendKind.Claude;
        CliHint.Text = UiText.Get(kind == BackendKind.Claude ? "ClaudeLoginHint" : "CodexLoginHint");
        var endpoint = BackendProfile.ParseEndpoint(EndpointInput.Text);
        var auth = ClaudeMethods[ClaudeAuthPicker.SelectedIndex];
        var interactive = kind == BackendKind.Codex || auth is ClaudeAuthMethod.CliDefault or ClaudeAuthMethod.Subscription or ClaudeAuthMethod.Console or ClaudeAuthMethod.Sso;
        AccountLoginButton.IsVisible = AccountLogoutButton.IsVisible = interactive;
        AccountDeviceButton.IsVisible = kind == BackendKind.Codex;
        AccountTokenButton.IsVisible = kind == BackendKind.Claude && auth == ClaudeAuthMethod.OAuthToken;
        ClaudeConnectionHost.IsVisible = kind == BackendKind.Claude;
        _claudeConnection.Show(auth);
        var hasReference = kind == BackendKind.OpenAi ? HasReference(endpoint) :
            _profile.Kind == kind && _profile.SecretReference is not null && _profile.ClaudeAuthentication == auth;
        KeyField.IsVisible = kind == BackendKind.OpenAi || kind == BackendKind.Claude && auth is ClaudeAuthMethod.ApiKey or ClaudeAuthMethod.OAuthToken;
        KeyLabel.Text = UiText.Get(auth == ClaudeAuthMethod.OAuthToken && kind == BackendKind.Claude ? "OAuthToken" : "ApiKey");
        RemoveKey.IsVisible = KeyField.IsVisible && hasReference;
        if (!hasReference)
        {
            RemoveKey.IsChecked = false;
        }

        KeyHint.Text = SecretStatus.Describe(hasReference, _profile.SecretHint);
        KeyStatusIcon.Classes.Set("success", hasReference);
        KeyStatusIcon.Classes.Set("faint", !hasReference);
    }

    private bool HasReference(Uri? endpoint)
    {
        if (endpoint is null || _profile.SecretReference is not { } reference)
        {
            return false;
        }

        var expected = BackendSettings.Reference(_scope, endpoint);
        return string.Equals(reference, expected, StringComparison.Ordinal);
    }

    private async void SaveAsync(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_saving)
        {
            return;
        }

        Error.IsVisible = false;
        var kind = Kinds[BackendPicker.SelectedIndex];
        var executable = Executable.Text?.Trim();
        if (kind != BackendKind.OpenAi && !string.IsNullOrEmpty(executable) &&
            (!Path.IsPathFullyQualified(executable) || !File.Exists(executable)))
        {
            Error.Text = UiText.Get("InvalidExecutable");
            Error.IsVisible = true;
            return;
        }

        var profile = _profile with { Kind = kind, Name = string.IsNullOrWhiteSpace(ProfileName.Text) ? null : ProfileName.Text.Trim() };
        if (kind == BackendKind.OpenAi)
        {
            if (!int.TryParse(ContextWindowInput.Text, out var contextWindow) || contextWindow < 1024)
            {
                Error.Text = UiText.Get("InvalidContextWindow");
                Error.IsVisible = true;
                return;
            }

            if (!TryReadOptional(MaxTokensInput.Text, (256, 1_000_000), out var maxTokens) ||
                !TryReadOptional(MaxCallsInput.Text, (1, 500), out var maxCalls))
            {
                Error.Text = UiText.Get("InvalidGenerationLimits");
                Error.IsVisible = true;
                return;
            }

            profile = profile with
            {
                Endpoint = EndpointInput.Text?.Trim(), Model = ModelInput.Text, ContextWindow = contextWindow,
                Vision = VisionOption.IsChecked == true, TextToolCalls = TextToolCallsOption.IsChecked == true,
                MaxOutputTokens = maxTokens, MaxModelCalls = maxCalls,
                Temperature = _temperatureChanged || _profile.Temperature is not null ? Math.Round(TemperatureInput.Value, 2) : null
            };
        }
        else
        {
            var directory = ConfigDirectoryInput.Text?.Trim();
            if (!string.IsNullOrEmpty(directory) && !Path.IsPathFullyQualified(directory))
            {
                Error.Text = UiText.Get("ConfigDirectoryInvalid");
                Error.IsVisible = true;
                return;
            }

            profile = profile with
            {
                ExtraArguments = kind == BackendKind.Claude && !string.IsNullOrWhiteSpace(ExtraArgumentsInput.Text) ? ExtraArgumentsInput.Text.Trim() : null,
                Executable = executable, ConfigDirectory = string.IsNullOrEmpty(directory) ? null : directory,
                ClaudeAuthentication = kind == BackendKind.Claude ? ClaudeMethods[ClaudeAuthPicker.SelectedIndex] : default
            };
        }

        _saving = true;
        SetInputsEnabled(false);
        var key = KeyInput.Text;
        KeyInput.Text = null;
        var removing = RemoveKey.IsChecked == true;
        profile = profile with { SecretHint = SecretStatus.Hint(key, removing ? null : _profile.SecretHint) };
        var draft = (profile, key, removing);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var saved = await Task.Run(() => _settings.SaveAsync(_scope, draft, timeout.Token));
            if (saved.Kind == BackendKind.Claude)
            {
                var advanced = _claudeConnection.Read(saved.ClaudeAuthentication);
                var connection = await Task.Run(() => _settings.SaveClaudeConnectionAsync(_scope, advanced, timeout.Token));
                saved = saved with { ClaudeConnection = connection };
            }

            if (Saved is { } publish)
            {
                await publish(saved);
            }
        }
        catch (Exception error)
        {
            Error.Text = error is ArgumentException ? error.Message : UiText.Get("KeychainUnavailable");
            Error.IsVisible = true;
        }
        finally
        {
            _saving = false;
            SetInputsEnabled(true);
        }
    }

    private static bool TryReadOptional(string? text, (int Minimum, int Maximum) range, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ||
            parsed < range.Minimum || parsed > range.Maximum)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private void SetInputsEnabled(bool enabled)
    {
        BackendPicker.IsEnabled = enabled && _profile.Kind == BackendKind.None;
        CliOptions.IsEnabled = enabled;
        ApiOptions.IsEnabled = enabled;
        ProfileName.IsEnabled = enabled;
        SaveButton.IsEnabled = enabled;
        KeyInput.IsEnabled = enabled;
        RemoveKey.IsEnabled = enabled;
    }
}
