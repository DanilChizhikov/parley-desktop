using Avalonia.Controls;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Settings;

internal sealed partial class BackendSettingsDialog : Window
{
    private static readonly BackendKind[] Kinds = [BackendKind.Claude, BackendKind.Codex, BackendKind.OpenAi];

    private readonly BackendSettings _settings;
    private readonly WorkspaceProject _project;
    private bool _saving;

    internal BackendSettingsDialog(BackendSettings settings, WorkspaceProject project)
    {
        _settings = settings;
        _project = project;
        InitializeComponent();
        Title = UiText.Get("BackendSettings");
        ProjectPath.Text = project.Root;
        BackendLabel.Text = UiText.Get("BackendLabel");
        BackendPicker.ItemsSource = Kinds.Select(BackendName).ToArray();
        BackendPicker.SelectedIndex = Array.IndexOf(Kinds, project.Profile.Kind);
        if (BackendPicker.SelectedIndex < 0)
        {
            BackendPicker.SelectedIndex = 0;
        }

        Executable.Text = project.Profile.Executable;
        Executable.PlaceholderText = UiText.Get("ExecutablePath");
        EndpointInput.Text = project.Profile.Endpoint ?? "https://api.openai.com/v1";
        EndpointInput.PlaceholderText = UiText.Get("ApiEndpoint");
        ModelInput.Text = project.Profile.Model;
        ModelInput.PlaceholderText = UiText.Get("ApiModel");
        KeyInput.PlaceholderText = UiText.Get("ApiKey");
        RemoveKey.Content = UiText.Get("RemoveKey");
        SaveButton.Content = UiText.Get("Save");
        CancelButton.Content = UiText.Get("CancelAction");
        BackendPicker.SelectionChanged += (_, _) => Render();
        EndpointInput.TextChanged += (_, _) => Render();
        SaveButton.Click += SaveAsync;
        CancelButton.Click += (_, _) => Close();
        Closing += (_, args) => args.Cancel = _saving;
        Render();
    }

    internal static string BackendName(BackendKind kind) => UiText.Get("Backend" + kind);

    private void Render()
    {
        var kind = Kinds[BackendPicker.SelectedIndex];
        ApiOptions.IsVisible = kind == BackendKind.OpenAi;
        CliOptions.IsVisible = kind != BackendKind.OpenAi;
        CliHint.Text = UiText.Get(kind == BackendKind.Claude ? "ClaudeLoginHint" : "CodexLoginHint");
        var endpoint = BackendProfile.ParseEndpoint(EndpointInput.Text);
        var hasReference = HasReference(endpoint);
        RemoveKey.IsVisible = hasReference;
        if (!hasReference)
        {
            RemoveKey.IsChecked = false;
        }

        KeyHint.Text = UiText.Get(hasReference ? "KeepKeyHint" : "NewKeyHint");
    }

    private bool HasReference(Uri? endpoint)
    {
        if (endpoint is null || _project.Profile.SecretReference is not { } reference)
        {
            return false;
        }

        var expected = BackendSettings.Reference(_project.Root, endpoint);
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

        var profile = new BackendProfile(kind);
        if (kind == BackendKind.OpenAi)
        {
            var endpoint = EndpointInput.Text?.Trim();
            profile = profile with { Endpoint = endpoint, Model = ModelInput.Text, SecretReference = _project.Profile.SecretReference };
        }
        else
        {
            profile = profile with { Executable = executable };
        }

        _saving = true;
        SetInputsEnabled(false);
        var key = KeyInput.Text;
        KeyInput.Text = null;
        var draft = (profile, key, RemoveKey.IsChecked == true);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var saved = await Task.Run(() => _settings.SaveAsync(_project.Root, draft, timeout.Token));
            _saving = false;
            Close(saved);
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
        BackendPicker.IsEnabled = enabled;
        CliOptions.IsEnabled = enabled;
        ApiOptions.IsEnabled = enabled;
        CancelButton.IsEnabled = enabled;
        SaveButton.IsEnabled = enabled;
    }
}
