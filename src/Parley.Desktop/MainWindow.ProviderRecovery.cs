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

        var header = Parley.Desktop.Chat.Cards.RequestCardParts.Header(Appearance.IconGeometry.Key,
            UiText.Format(CanSignIn(profile, code) ? "SignInTo" : "CheckSettingsOf", profile.DisplayName), "warning");
        var message = Parley.Desktop.Chat.Cards.RequestCardParts.Description(ChatTranscript.ErrorMessage(code));
        Interaction.Children.Add(header);
        Interaction.Children.Add(message);
        var buttons = Parley.Desktop.Chat.Cards.RequestCardParts.Actions();
        var dismiss = new Button { Content = UiText.Get("DismissProviderRecovery"), IsEnabled = !_busyVisible, Classes = { "quiet" } };
        dismiss.Click += (_, _) =>
        {
            _dismissedProviderErrors[chat.Session.Id] = transcript.ErrorRevision;
            RenderInteraction(chat);
        };
        buttons.Children.Add(dismiss);
        var settings = new Button { Content = UiText.Get("ConfigureProvider"), IsEnabled = !_busyVisible };
        settings.Click += (_, _) => OpenSettings(SettingsCategory.Providers);
        buttons.Children.Add(settings);
        if (profile.Kind is BackendKind.Claude or BackendKind.Codex)
        {
            var status = new Button { Content = UiText.Get("CheckStatus"), IsEnabled = !_busyVisible };
            status.Click += (_, _) => RunAsync(async () =>
            {
                await RunAccountActionAsync(chat, profile, ProviderAccountAction.Status);
                _dismissedProviderErrors[chat.Session.Id] = transcript.ErrorRevision;
            });
            buttons.Children.Add(status);
        }

        if (CanSignIn(profile, code))
        {
            var signIn = new Button { Content = UiText.Get("AccountLogin"), IsEnabled = !_busyVisible, Classes = { "primary" } };
            signIn.Click += (_, _) => RunAsync(() => RunAccountActionAsync(chat, profile, ProviderAccountAction.Login));
            buttons.Children.Add(signIn);
        }

        Interaction.Children.Add(buttons);
        InteractionCard.Classes.Set("attention", true);
        InteractionCard.IsVisible = true;
    }

    private static bool CanSignIn(BackendProfile profile, string code) => (profile.Kind, code) switch
    {
        (BackendKind.Codex, "codex_auth_required") => profile.SecretReference is null,
        (BackendKind.Claude, "claude_auth_required") => profile.ClaudeAuthentication is
            ClaudeAuthMethod.CliDefault or ClaudeAuthMethod.Subscription or ClaudeAuthMethod.Console or ClaudeAuthMethod.Sso,
        _ => false,
    };

    private async Task RunAccountActionAsync(ProjectChat chat, BackendProfile profile, ProviderAccountAction action)
    {
        var title = UiText.Get(action == ProviderAccountAction.Status ? "CheckStatus" : "AccountLogin");
        var account = (profile, chat.WorkingDirectory, action);
        var dialog = new CliAccountDialog(_processes, (title, action),
            (host, token) => _backend.RunProviderAccountAsync(account, host, token))
        {
            OpenLinksAutomatically = _workspace.Preferences.OpenSignInLinks
        };
        await dialog.ShowDialog(this);
    }
}
