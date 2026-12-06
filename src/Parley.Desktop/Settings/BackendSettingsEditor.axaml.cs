using Avalonia.Controls;
using Parley.Core.Claude;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class BackendSettingsEditor : UserControl
{
    private static readonly BackendKind[] Kinds = [BackendKind.Claude, BackendKind.Codex, BackendKind.OpenAi];
    private static readonly ClaudeAuthMethod[] ClaudeMethods = Enum.GetValues<ClaudeAuthMethod>();

    private readonly BackendSettings _settings;
    private readonly BackendProfile _profile;
    private readonly string _scope;
    private readonly ClaudeConnectionEditor _claudeConnection;
    private bool _saving;

    internal event Func<BackendProfile, Task>? Saved;

    internal BackendSettingsEditor(BackendSettings settings, BackendProfile profile, string scope)
    {
        _settings = settings;
        _profile = profile;
        _scope = scope;
        InitializeComponent();
        _claudeConnection = new ClaudeConnectionEditor(profile.ClaudeConnection);
        ClaudeConnectionHost.Content = _claudeConnection;
        ProfileName.Text = profile.Name;
        ProfileName.PlaceholderText = UiText.Get("ProfileName");
        BackendLabel.Text = UiText.Get("BackendLabel");
        BackendPicker.ItemsSource = Kinds.Select(BackendName).ToArray();
        BackendPicker.SelectedIndex = Array.IndexOf(Kinds, profile.Kind);
        BackendPicker.IsEnabled = profile.Kind == BackendKind.None;
        if (BackendPicker.SelectedIndex < 0)
        {
            BackendPicker.SelectedIndex = 0;
        }

        Executable.Text = profile.Executable;
        Executable.PlaceholderText = UiText.Get("ExecutablePath");
        ConfigDirectoryInput.Text = profile.ConfigDirectory;
        ConfigDirectoryInput.PlaceholderText = UiText.Get("ConfigDirectory");
        ClaudeAuthPicker.ItemsSource = ClaudeMethods.Select(method => UiText.Get("ClaudeAuth" + method)).ToArray();
        ClaudeAuthPicker.SelectedIndex = Math.Max(0, Array.IndexOf(ClaudeMethods, profile.ClaudeAuthentication));
        EndpointInput.Text = profile.Endpoint ?? "http://localhost:1234/v1";
        EndpointInput.PlaceholderText = UiText.Get("ApiEndpoint");
        ModelInput.Text = profile.Model;
        ModelInput.PlaceholderText = UiText.Get("OptionalModel");
        ContextWindowInput.Text = profile.ContextWindow.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ContextWindowInput.PlaceholderText = UiText.Get("ContextWindow");
        VisionOption.Content = UiText.Get("VisionOption");
        VisionOption.IsChecked = profile.Vision;
        TextToolCallsOption.Content = UiText.Get("TextToolCallsOption");
        TextToolCallsOption.IsChecked = profile.TextToolCalls;
        KeyInput.PlaceholderText = UiText.Get("ApiKey");
        RemoveKey.Content = UiText.Get("RemoveKey");
        SaveButton.Content = UiText.Get("Save");
        BackendPicker.SelectionChanged += (_, _) => Render();
        EndpointInput.TextChanged += (_, _) => Render();
        ClaudeAuthPicker.SelectionChanged += (_, _) => Render();
        SaveButton.Click += SaveAsync;
        Render();
    }

    internal static string BackendName(BackendKind kind) => UiText.Get("Backend" + kind);

    private void Render()
    {
        var kind = Kinds[BackendPicker.SelectedIndex];
        ApiOptions.IsVisible = kind == BackendKind.OpenAi;
        CliOptions.IsVisible = kind != BackendKind.OpenAi;
        ClaudeAuthPicker.IsVisible = kind == BackendKind.Claude;
        CliHint.Text = UiText.Get(kind == BackendKind.Claude ? "ClaudeLoginHint" : "CodexLoginHint");
        var endpoint = BackendProfile.ParseEndpoint(EndpointInput.Text);
        var auth = ClaudeMethods[ClaudeAuthPicker.SelectedIndex];
        ClaudeConnectionHost.IsVisible = kind == BackendKind.Claude;
        _claudeConnection.Show(auth);
        var hasReference = kind == BackendKind.OpenAi ? HasReference(endpoint) :
            _profile.Kind == kind && _profile.SecretReference is not null && _profile.ClaudeAuthentication == auth;
        KeyInput.IsVisible = kind != BackendKind.Claude || auth is ClaudeAuthMethod.ApiKey or ClaudeAuthMethod.OAuthToken;
        KeyHint.IsVisible = KeyInput.IsVisible;
        KeyInput.PlaceholderText = UiText.Get(auth == ClaudeAuthMethod.OAuthToken && kind == BackendKind.Claude ? "OAuthToken" : "ApiKey");
        RemoveKey.IsVisible = KeyInput.IsVisible && hasReference;
        if (!hasReference)
        {
            RemoveKey.IsChecked = false;
        }

        KeyHint.Text = UiText.Get(hasReference ? "KeepKeyHint" : "NewKeyHint");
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

            profile = profile with
            {
                Endpoint = EndpointInput.Text?.Trim(), Model = ModelInput.Text, ContextWindow = contextWindow,
                Vision = VisionOption.IsChecked == true, TextToolCalls = TextToolCallsOption.IsChecked == true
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
                Executable = executable, ConfigDirectory = string.IsNullOrEmpty(directory) ? null : directory,
                ClaudeAuthentication = kind == BackendKind.Claude ? ClaudeMethods[ClaudeAuthPicker.SelectedIndex] : default
            };
        }

        _saving = true;
        SetInputsEnabled(false);
        var key = KeyInput.Text;
        KeyInput.Text = null;
        var draft = (profile, key, RemoveKey.IsChecked == true);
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
