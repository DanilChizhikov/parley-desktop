using Avalonia.Controls;
using Avalonia.Media;
using Parley.Core.Claude;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<Guid, int> _dismissedProviderErrors = [];

    private void RenderProviderRecovery(ProjectChat chat)
    {
        var profile = chat.Session.Profile;
        var transcript = chat.Transcript;
        var code = transcript.LastErrorCode;
        if (chat.IsRunning || !ComposerProfile.SameAccount(profile) ||
            _dismissedProviderErrors.GetValueOrDefault(chat.Session.Id) == transcript.ErrorRevision ||
            code is not ("claude_auth_required" or "codex_auth_required" or "openai_authentication" or "openai_secret_unavailable" or
                "claude_cli_not_found" or "codex_cli_not_found"))
        {
            return;
        }

        var title = new TextBlock { Text = UiText.Get("ProviderRecoveryTitle"), Classes = { "heading" } };
        var message = new TextBlock { Text = ChatTranscript.ErrorMessage(code), TextWrapping = TextWrapping.Wrap };
        Interaction.Children.Add(title);
        Interaction.Children.Add(message);
        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        if (CanSignIn(profile, code))
        {
            var signIn = new Button { Content = UiText.Get("AccountLogin"), IsEnabled = !_working, Classes = { "primary" } };
            signIn.Click += (_, _) => RunAsync(() => SignInFromChatAsync(chat, profile));
            buttons.Children.Add(signIn);
        }

        var settings = new Button { Content = UiText.Get("ConfigureProvider"), IsEnabled = !_working };
        settings.Click += (_, _) => OpenSettings(SettingsCategory.Providers);
        buttons.Children.Add(settings);
        var dismiss = new Button { Content = UiText.Get("DismissProviderRecovery"), IsEnabled = !_working, Classes = { "quiet" } };
        dismiss.Click += (_, _) =>
        {
            _dismissedProviderErrors[chat.Session.Id] = transcript.ErrorRevision;
            RenderInteraction(chat);
        };
        buttons.Children.Add(dismiss);
        Interaction.Children.Add(buttons);
        InteractionCard.IsVisible = true;
    }

    private static bool CanSignIn(BackendProfile profile, string code) => (profile.Kind, code) switch
    {
        (BackendKind.Codex, "codex_auth_required") => profile.SecretReference is null,
        (BackendKind.Claude, "claude_auth_required") => profile.ClaudeAuthentication is
            ClaudeAuthMethod.CliDefault or ClaudeAuthMethod.Subscription or ClaudeAuthMethod.Console or ClaudeAuthMethod.Sso,
        _ => false,
    };

    private async Task SignInFromChatAsync(ProjectChat chat, BackendProfile profile)
    {
        const ProviderAccountAction action = ProviderAccountAction.Login;
        var title = UiText.Get("AccountLogin");
        var account = (profile, chat.WorkingDirectory, action);
        var dialog = new CliAccountDialog(_processes, (title, action),
            (host, token) => _backend.RunProviderAccountAsync(account, host, token));
        await dialog.ShowDialog(this);
    }
}
