using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Chat.Launch;
using Parley.Desktop.Configuration;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private const int TrustPreviewLength = 300;

    private readonly Dictionary<string, (DateTime Modified, ProjectSharedSettings Settings, string Fingerprint)?> _sharedSettings =
        new(WorkspacePaths.Comparer);

    private void ConfigureLaunch(ProjectChat chat, string root)
    {
        chat.CreateLaunchedBackend = (profile, launch) => _backend.Create(profile, launch);
        chat.ReadLaunchArguments = () =>
        {
            var profile = chat.Session.Profile;
            var settings = TrustedSettings(root);
            var directories = settings is null ? [] : ProjectSharedContext.Directories(root, settings);
            if (chat.ProjectFolders is { } folders)
                directories = folders.Paths;
            var arguments = ClaudeArgumentBuilder.Build(profile.ExtraArguments, directories);
            var plugins = Path.Combine(WorkspacePaths.SettingsDirectory(), "claude-skills");
            try
            {
                var plugin = ClaudeProjectSkills.PreparePlugin(plugins, chat.Session.Id, (root, chat.WorkingDirectory), chat.EnabledClaudeSkills);
                return plugin is null ? arguments : [.. arguments, "--plugin-dir", plugin];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return arguments;
            }
        };
        chat.ReadProjectInstructions = () =>
        {
            var personal = _workspace.Find(root)?.Instructions;
            var settings = TrustedSettings(root);
            var shared = settings is null ? null : ProjectSharedContext.Instructions(root, settings);
            return string.Join("\n\n", new[] { personal, shared }.Where(text => !string.IsNullOrWhiteSpace(text)));
        };
    }

    private (ProjectSharedSettings Settings, string Fingerprint)? SharedSettings(string root)
    {
        var path = ProjectSharedSettingsFile.PathFor(root);
        var modified = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_sharedSettings.TryGetValue(root, out var cached) && (cached?.Modified ?? DateTime.MinValue) == modified)
        {
            return cached is { } value ? (value.Settings, value.Fingerprint) : null;
        }

        var read = modified == DateTime.MinValue ? null : ProjectSharedSettingsFile.Read(root);
        _sharedSettings[root] = read is { } loaded ? (modified, loaded.Settings, loaded.Fingerprint) : null;
        return read;
    }

    private ProjectSharedSettings? TrustedSettings(string root)
    {
        if (SharedSettings(root) is not { } shared || shared.Settings.IsEmpty)
        {
            return null;
        }

        return _workspace.Find(root)?.TrustedSettingsFingerprint == shared.Fingerprint ? shared.Settings : null;
    }

    private Control? TrustCard(WorkspaceProject project)
    {
        if (SharedSettings(project.Root) is not { } shared || shared.Settings.IsEmpty ||
            project.TrustedSettingsFingerprint == shared.Fingerprint || project.DismissedSettingsFingerprint == shared.Fingerprint)
        {
            return null;
        }

        var settings = shared.Settings;
        var lines = new List<string>();
        if (settings.ExtraDirectories.Count > 0)
        {
            lines.Add(UiText.Format("TrustDirectories", string.Join(", ", settings.ExtraDirectories)));
        }

        if (settings.UseInstructionFiles)
        {
            lines.Add(UiText.Get("TrustStandardFiles"));
        }

        if (settings.InstructionFiles.Count > 0)
        {
            lines.Add(UiText.Format("TrustInstructionFiles", string.Join(", ", settings.InstructionFiles)));
        }

        if (!string.IsNullOrWhiteSpace(settings.Instructions))
        {
            var text = settings.Instructions.Trim();
            var preview = text.Length > TrustPreviewLength ? text[..TrustPreviewLength] + "…" : text;
            lines.Add(UiText.Format("TrustInstructions", preview));
        }

        var header = RequestCardParts.Header(IconGeometry.ShieldCheck, UiText.Get("TrustTitle"), "working");
        var details = new TextBlock { Text = string.Join("\n", lines), TextWrapping = TextWrapping.Wrap };
        details.Classes.Add("small");
        var note = Typography.Text(UiText.Get("TrustNote"), "caption");
        note.TextWrapping = TextWrapping.Wrap;
        var actions = RequestCardParts.Actions();
        var later = new Button { Content = UiText.Get("NotNow") };
        later.Classes.Add("quiet");
        later.Classes.Add("small");
        later.Click += (_, _) => RunAsync(() => UpdateProjectAsync(project.Root, current => current with { DismissedSettingsFingerprint = shared.Fingerprint }));
        var preferences = new Button { Content = UiText.Get("OpenPreferences") };
        preferences.Classes.Add("small");
        preferences.Click += (_, _) => OpenSettings(SettingsCategory.Project);
        var trust = new Button { Content = UiText.Get("Trust") };
        trust.Classes.Add("small");
        trust.Classes.Add("primary");
        trust.Click += (_, _) => RunAsync(async () =>
        {
            await UpdateProjectAsync(project.Root, current => current with { TrustedSettingsFingerprint = shared.Fingerprint });
            var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("TrustSaved"));
            ShowToast(toast);
        });
        actions.Children.Add(later);
        actions.Children.Add(preferences);
        actions.Children.Add(trust);
        var content = new StackPanel { Spacing = 8, Children = { header, details, note, actions } };
        var card = new Border { Child = content, Padding = new Thickness(12, 10) };
        card.Classes.Add("callout");
        card.Classes.Add("working");
        return card;
    }

    private async Task SaveSharedSettingsAsync(string root, ProjectSharedSettings settings)
    {
        var fingerprint = ProjectSharedSettingsFile.Write(root, settings);
        _sharedSettings.Remove(root);
        await UpdateProjectAsync(root, project => project with { TrustedSettingsFingerprint = fingerprint });
    }
}
