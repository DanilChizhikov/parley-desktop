using Avalonia.Input;
using Parley.Desktop.Appearance;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Relay;
using Parley.Desktop.PersonalDot.Views;
using Parley.Desktop.Properties;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly DotWorkspaceView _personalDot;
    private bool _personalDotMode;
    private bool _dotSidebarCollapsed;

    private DotWorkspaceView CreatePersonalDot(string directory, bool preview, Action? profileGuard)
    {
        IDotViewService service = preview
            ? new DotWorkspaceService(new DotWorkspaceStore(directory, _locks, profileGuard), new DotPreviewTransport())
            : RelayWorkspaceService.CreateLive(new RelayWorkspaceStore(directory, _locks, profileGuard), _secrets);
        return new DotWorkspaceView(service, _secrets, () => _workspace.Projects);
    }

    private void BindPersonalDot()
    {
        LineIcon.Label(PersonalDotRailButton, UiText.Get("DotPersonalDot"));
        PersonalDotRailButton.Click += (_, _) => ShowPersonalDot();
        DotSidebarHost.Content = _personalDot.Sidebar;
        DotViewHost.Content = _personalDot.Main;
        DotTitleHost.Content = _personalDot.Title;
        DotStatusHost.Content = _personalDot.Footer;
    }

    private void ShowPersonalDot()
    {
        if (SettingsView.IsVisible)
            CloseSettings();
        _personalDotMode = true;
        _personalDot.Start();
        UpdateScreenChrome();
        PersonalDotRailButton.Focus();
    }

    private void LeavePersonalDot()
    {
        if (!_personalDotMode)
            return;
        _personalDot.CloseContext();
        _personalDotMode = false;
        UpdateScreenChrome();
    }

    private void HandlePersonalDotShortcut(KeyEventArgs args, KeyModifiers primary)
    {
        if (args.Key == Key.Escape && _personalDot.CloseContext())
            args.Handled = true;
        else if ((args.Key == Key.N || args.Key == Key.T) && args.KeyModifiers == primary)
        {
            _personalDot.NewConversation();
            args.Handled = true;
        }
        else if (args.Key == Key.K && args.KeyModifiers == primary)
        {
            _personalDot.FocusSearch();
            args.Handled = true;
        }
        else if (args.Key == Key.B && args.KeyModifiers == primary)
        {
            SetSidebarCollapsed(!_dotSidebarCollapsed);
            args.Handled = true;
        }
        else if (args.Key == Key.I && args.KeyModifiers == primary)
        {
            _personalDot.ToggleDetails();
            args.Handled = true;
        }
        else if (args.Key == Key.OemComma && args.KeyModifiers == primary)
        {
            _personalDot.OpenConnection();
            args.Handled = true;
        }
    }

    private void OpenPersonalDotPreview(string screen)
    {
        var state = DotPreviewFixtures.Create(screen);
        var tab = screen == "dot-tasks" ? "Tasks" : screen == "dot-graph" ? "Graph" : "Chat";
        _personalDot.ShowPreview(state, tab);
        ShowPersonalDot();
        if (screen == "dot-settings")
            _personalDot.OpenConnection();
    }
}
