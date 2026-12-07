using Avalonia.Controls;
using Avalonia.Threading;
using Parley.Desktop.Chat;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    internal PreviewScenario StartScenario { get; set; }
    internal ChatDetailsSection StartDetails { get; set; }
    internal Settings.SettingsCategory StartSettings { get; set; }

    private void BindPreview()
    {
        if (_previewDirectory is null)
        {
            return;
        }

        Title = UiText.Get("PreviewWindowTitle");
        WorkspaceHeading.Text = Title;
        PreviewScenariosLabel.Text = UiText.Get("PreviewScenarios");
        PreviewScenariosButton.IsVisible = true;
        var menu = new MenuFlyout();
        var scenarios = Enum.GetValues<PreviewScenario>();
        for (var index = 1; index < scenarios.Length; index++)
        {
            var scenario = scenarios[index];
            var item = new MenuItem { Header = UiText.Get("Preview" + scenario) };
            item.Click += (_, _) => RunAsync(() => LaunchPreviewScenarioAsync(scenario));
            menu.Items.Add(item);
        }

        PreviewScenariosButton.Flyout = menu;
    }

    private async Task LaunchPreviewScenarioAsync(PreviewScenario scenario)
    {
        if (_previewDirectory is null)
        {
            return;
        }

        ProjectPane.SelectedItem = ChatTab;
        if (scenario == PreviewScenario.Delegation && RolePresetCatalog.BuiltIn("orchestrator") is { } preset)
        {
            var role = preset with { HandoffMode = RoleHandoffMode.AskApproval };
            await NewSessionAsync(role);
        }

        var command = PreviewBackend.Command(scenario);
        await SendAsync(command);
        if (scenario is PreviewScenario.Todos or PreviewScenario.LongTurn or PreviewScenario.Subagents)
        {
            var details = scenario switch
            {
                PreviewScenario.Todos => ChatDetailsSection.Todos,
                PreviewScenario.Subagents => ChatDetailsSection.Agents,
                _ => ChatDetailsSection.Tasks,
            };
            ShowDetails(details);
        }
    }

    private void ShowPreview()
    {
        if (_previewDirectory is not null)
        {
            CloseSettings();
            Dispatcher.UIThread.Post(() => PreviewScenariosButton.Flyout?.ShowAt(PreviewScenariosButton));
            return;
        }

        var directory = Directory.CreateTempSubdirectory("parley-preview-");
        var preview = new MainWindow(directory.FullName, preview: true) { WindowStartupLocation = WindowStartupLocation.CenterOwner };
        preview.Show(this);
    }
}
