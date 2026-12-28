using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private async Task<bool> RequestUnityDiagnosticsAsync(ProjectChat chat, PermissionMode mode)
    {
        var target = await chat.PrepareUnityDiagnosticsAsync(mode, _lifetime.Token);
        if (target is null)
        {
            return true;
        }

        if (Chat != chat || chat.IsRunning || !chat.CanCompose)
        {
            return false;
        }

        var title = UiText.Get("UnityDiagnostics");
        var editor = $"{target.Root} :{target.Port}";
        var message = UiText.Format("AllowUnityDiagnosticsMessage", editor, target.Pid);
        var approve = UiText.Get("Approve");
        var skip = UiText.Get("SkipUnityDiagnostics");
        var choice = await ChoiceDialog.ShowAsync(this, (title, message), approve, skip);
        if (choice < 0 || Chat != chat || chat.IsRunning || !chat.CanCompose)
        {
            return false;
        }

        chat.SetUnityDiagnosticConsent(target, choice == 0);
        return true;
    }
}
