using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Core;
using Parley.Core.Claude;
using Parley.Desktop.Properties;
using System.Text;
using System.Text.RegularExpressions;

using Parley.Desktop.Shell;

namespace Parley.Desktop.Settings;

internal sealed class CliAccountDialog : DialogView<bool>, IClaudeInteractiveHost
{
    private static readonly Regex TerminalControl = new("\\x1B\\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private static readonly Regex HttpsLink = new("https://[^\\s<>]+", RegexOptions.Compiled);

    private readonly TextBox _output = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _code = new() { PasswordChar = '●' };
    private readonly Button _submit = new();
    private readonly Button _link = new() { IsEnabled = false };
    private readonly TextBlock _status = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IProcessRunner _runner;
    private StreamWriter? _input;
    private Uri? _url;
    private bool _opened;

    internal bool OpenLinksAutomatically { get; init; }
    internal bool Preview { get; init; }

    internal CliAccountDialog(IProcessRunner runner, (string Title, ProviderAccountAction Action) action,
        Func<IClaudeInteractiveHost, CancellationToken, Task<int>> execute)
    {
        _runner = runner;
        Title = action.Title;
        Placement = DialogPlacement.Top;
        _code.PlaceholderText = UiText.Get("CliVerificationCode");
        _submit.Content = UiText.Get("SendVerificationCode");
        _submit.Click += async (_, _) => await SendCodeAsync();
        _link.Content = UiText.Get("OpenSignInLink");
        _link.Click += async (_, _) =>
        {
            if (_url is { } url)
            {
                await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(url);
            }
        };
        var close = new Button { Content = UiText.Get("CloseDialog"), IsCancel = true };
        close.Classes.Add("quiet");
        close.Click += (_, _) => Close();
        var verification = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, IsVisible = action.Action == ProviderAccountAction.Login };
        Grid.SetColumn(_submit, 1);
        verification.Children.Add(_code);
        verification.Children.Add(_submit);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
        actions.Children.Add(_link);
        actions.Children.Add(close);
        _output.Height = 180;
        _output.FontFamily = Appearance.Typography.Mono;
        _output.FontSize = Appearance.Typography.Small;
        _link.Classes.Add("primary");
        var fields = new StackPanel { Spacing = 12, Children = { _output, _status, verification } };
        SetLayout(fields, actions, (Appearance.IconGeometry.Key, null, "muted"));
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        Opened += async (_, _) =>
        {
            if (Preview)
            {
                _output.Text = UiText.Get("PreviewCliOutput");
                _status.Text = UiText.Get("PreviewCliWaiting");
                return;
            }

            _status.Text = UiText.Get("CheckingProvider");
            var token = _lifetime.Token;
            try
            {
                var exit = await execute(this, token);
                _status.Text = UiText.Get(action.Action == ProviderAccountAction.Status
                    ? exit == 0 ? "CliSignedIn" : "CliSignInRequired"
                    : exit == 0 ? "CliAccountCompleted" : "CliAccountFailed");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                _status.Text = UiText.Get("CliAccountFailed");
            }
            finally
            {
                _code.IsEnabled = _submit.IsEnabled = false;
            }
        };
    }

    public async Task<int> RunAsync(ProcessRequest request, CancellationToken token)
    {
        await using var process = await _runner.StartAsync(request, token);
        await using var input = new StreamWriter(process.StandardInput, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        _input = input;
        try
        {
            var output = ReadAsync(process.StandardOutput, token);
            var error = ReadAsync(process.StandardError, token);
            var exit = process.WaitForExitAsync(token).AsTask();
            await Task.WhenAll(output, error, exit);
            return await exit;
        }
        finally
        {
            _input = null;
        }
    }

    private async Task ReadAsync(Stream source, CancellationToken token)
    {
        using var reader = new StreamReader(source, leaveOpen: true);
        var buffer = new char[512];
        while (await reader.ReadAsync(buffer, token) is var length && length > 0)
        {
            var text = new string(buffer, 0, length);
            text = TerminalControl.Replace(text, string.Empty);
            var output = (_output.Text ?? string.Empty) + text;
            var display = output.Length > 12_000 ? output[^12_000..] : output;
            _output.Text = display;
            var link = HttpsLink.Matches(display).LastOrDefault();
            if (link is not null && Uri.TryCreate(link.Value.TrimEnd('.', ')', ','), UriKind.Absolute, out var parsed) &&
                parsed.Scheme == Uri.UriSchemeHttps && parsed.UserInfo.Length == 0)
            {
                _url = parsed;
                _link.IsEnabled = true;
                if (OpenLinksAutomatically && !_opened && TopLevel.GetTopLevel(this) is { } owner)
                {
                    _opened = true;
                    _ = owner.Launcher.LaunchUriAsync(parsed);
                }
            }
        }
    }

    private async Task SendCodeAsync()
    {
        var token = _lifetime.Token;
        if (_input is not { } input || _code.Text is not { Length: > 0 } code)
        {
            return;
        }

        _code.Text = null;
        try
        {
            await input.WriteLineAsync(code.AsMemory(), token);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException)
        {
            _status.Text = UiText.Get("CliVerificationFailed");
        }
    }
}
