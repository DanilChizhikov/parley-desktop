using Avalonia.Controls;
using Avalonia.Threading;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private bool _previewRepositoryReady;
    private int _previewScenarioCount;

    internal PreviewScenario StartScenario { get; set; } = PreviewScenario.Showcase;
    internal ChatDetailsSection StartDetails { get; set; }
    internal SettingsCategory StartSettings { get; set; }
    internal DesktopTheme StartTheme { get; set; } = DesktopTheme.Dark;
    internal string? StartScreen { get; set; }
    internal string? StartDialog { get; set; }
    internal string? StartFile { get; set; }
    internal string? StartToast { get; set; }
    internal bool StartSplit { get; set; }

    private void ApplyWorkspaceTheme(DesktopTheme theme)
    {
        if (_previewDirectory is not null)
        {
            RequestedThemeVariant = Settings.DesktopThemes.Variant(theme);
        }
        else
        {
            Settings.DesktopThemes.Apply(theme);
        }
    }

    private void BindPreview()
    {
        if (_previewDirectory is null)
        {
            return;
        }

        Title = UiText.Get("PreviewWindowTitle");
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
        if (_previewDirectory is null || Project is not { } project || !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        ProjectPane.SelectedItem = ChatTab;
        ShowWorkspaceScreen();
        if (scenario == PreviewScenario.Empty && StartDialog != "review" && StartDetails != ChatDetailsSection.Changes)
        {
            await NewSessionAsync();
            return;
        }

        var preset = scenario == PreviewScenario.Delegation ? RolePresetCatalog.BuiltIn("orchestrator") : null;
        var role = preset is null ? null : preset with { HandoffMode = RoleHandoffMode.AskApproval };
        var defaultProfile = scenario is PreviewScenario.Lead or PreviewScenario.LeadSetup
            ? new BackendProfile(BackendKind.Codex) { Model = "gpt-5.5", Effort = "high" }
            : scenario == PreviewScenario.Showcase ? new BackendProfile(BackendKind.Claude) { Model = "opus-5.5", Effort = "high" } : project.Profile;
        var profile = role is null ? defaultProfile : ResolveRoleProfile(role, defaultProfile, project) ?? defaultProfile;
        var label = scenario == PreviewScenario.Showcase ? "composer-redesign" : scenario.ToString().ToLowerInvariant();
        var matches = project.Sessions.Any(session => session.WorktreeBranch == $"parley/{label}");
        var branch = matches ? $"parley/{label}-{++_previewScenarioCount}" : $"parley/{label}";
        var start = scenario is not (PreviewScenario.Lead or PreviewScenario.LeadSetup) &&
            _previewRepositoryReady && ChatPersistence.CanUseWorktree(profile.Kind) ? new WorktreeStart("main", branch) : null;
        var draft = (profile, _workspace.Preferences.DefaultPermission, string.Empty);
        var target = await OpenDraftCoreAsync(project, draft, (role, start, null));
        var name = UiText.Get(scenario == PreviewScenario.Showcase ? "PreviewShowcaseChatTitle" : "Preview" + scenario);
        await UpdateProjectAsync(target.Root, value =>
        {
            var sessions = value.Sessions.Select(session => session.Id == target.Session.Id ? session with { Title = name } : session).ToArray();
            return value with { Sessions = sessions };
        });
        if (scenario is PreviewScenario.Lead or PreviewScenario.LeadSetup)
        {
            if (scenario == PreviewScenario.LeadSetup)
            {
                Dispatcher.UIThread.Post(() => RunAsync(ConfigureLeadAsync), DispatcherPriority.Background);
                return;
            }
            var settings = new LeadSettings(profile, profile);
            await PrepareLeadParentAsync(target, profile, target.Session.Mode);
            var coordinator = GetLeadRun(target, settings);
            coordinator.Configure(settings);
            coordinator.Submit("Improve composer layout and determine minimum supported window width.", target.Session.Mode, profile);
            if (StartScreen == "lead")
            {
                ProjectPane.SelectedItem = LeadTab;
            }
            RenderLeadAgent(target);
            return;
        }
        if (scenario == PreviewScenario.Child)
        {
            await CreateRelatedChatAsync(target, "StartWorker");
            await _selectionLoad;
        }
        if (scenario == PreviewScenario.Trust)
        {
            var settings = new ProjectSharedSettings { UseInstructionFiles = true, Instructions = "Review the project before making changes." };
            ProjectSharedSettingsFile.Write(target.Root, settings);
            _sharedSettings.Remove(target.Root);
        }
        if (scenario == PreviewScenario.Suggestions)
        {
            var file = new ChatAttachment("tokens.md", "A short note on semantic palette tokens.", null);
            _attachments[ComposerScope] = [file];
            PromptInput.Text = "Review @REA";
            PromptInput.CaretOffset = PromptInput.Text.Length;
            await RefreshSuggestionsAsync();
        }
        if (scenario is PreviewScenario.ReadOnly or PreviewScenario.LeaseLost)
        {
            await target.SetPreviewLeaseAsync(scenario == PreviewScenario.ReadOnly, _lifetime.Token);
            return;
        }
        if (scenario is PreviewScenario.Empty or PreviewScenario.Trust or PreviewScenario.Suggestions)
        {
            RenderChat();
            return;
        }

        ChatAttachment[] previewAttachments = [];
        if (scenario == PreviewScenario.Images)
        {
            var bytes = PreviewBackend.PreviewImage("AppIcon.png");
            var image = new TurnImage("image/png", bytes);
            var attachment = new ChatAttachment("reference.png", null, image);
            previewAttachments = [attachment];
        }

        var prompt = scenario == PreviewScenario.Showcase ? "Make the composer pickers fit the new workspace design." : name;
        var command = PreviewBackend.Command(scenario);
        await SendAsync((command, prompt), previewAttachments);
        if (scenario == PreviewScenario.LongTurn)
        {
            await SendAsync((command, "Check the files under Appearance."));
            await SendAsync((command, "Summarize anything that needs attention."));
        }
        if (scenario is PreviewScenario.Todos or PreviewScenario.LongTurn or PreviewScenario.Subagents or PreviewScenario.ContextFull)
        {
            var details = scenario switch
            {
                PreviewScenario.Todos => ChatDetailsSection.Todos,
                PreviewScenario.Subagents => ChatDetailsSection.Agents,
                PreviewScenario.ContextFull => ChatDetailsSection.Usage,
                _ => ChatDetailsSection.Tasks,
            };
            ShowDetails(details);
        }
    }

    private async Task OpenPreviewStartAsync()
    {
        if (StartScreen?.StartsWith("dot", StringComparison.Ordinal) == true)
        {
            OpenPersonalDotPreview(StartScreen);
            return;
        }
        if (StartScreen is not ("empty" or "nochat"))
        {
            if (StartSplit)
            {
                await LaunchPreviewScenarioAsync(PreviewScenario.Markdown);
            }
            var scenario = StartDialog == "review" ? PreviewScenario.Empty
                : StartScreen == "agents" && StartScenario == PreviewScenario.Showcase ? PreviewScenario.Subagents : StartScenario;
            await LaunchPreviewScenarioAsync(scenario);
            if (StartSplit)
            {
                await ToggleSplitAsync();
            }
        }
        if (Chat is { } chat && (StartDetails == ChatDetailsSection.Changes || StartDialog == "review"))
        {
            await SeedPreviewChangesAsync(chat);
            RefreshWorktreeChanges(chat, invalidate: true);
        }
        if (StartDetails != ChatDetailsSection.None)
        {
            ShowDetails(StartDetails);
        }
        if (StartScreen == "files" || StartFile is not null)
        {
            await OpenPreviewFileAsync();
        }
        else if (StartScreen == "agents")
        {
            ShowAgentGraph();
        }
        if (StartSettings != SettingsCategory.None)
        {
            Dispatcher.UIThread.Post(() => OpenSettings(StartSettings), DispatcherPriority.Background);
        }
        if (StartDialog is { } dialog)
        {
            Dispatcher.UIThread.Post(() => RunAsync(() => ShowPreviewDialogAsync(dialog)), DispatcherPriority.Background);
        }
        if (StartToast is { } toast)
        {
            Dispatcher.UIThread.Post(() => ShowPreviewToast(toast), DispatcherPriority.Background);
        }
    }

    private async Task OpenPreviewFileAsync()
    {
        ProjectPane.SelectedItem = FilesTab;
        if (StartFile == "unavailable")
        {
            FilePane.SetRoot(null, null);
            return;
        }
        if (Project is not { } project || StartFile == "none")
        {
            return;
        }

        var root = Chat?.WorkingDirectory ?? project.Root;
        var fileName = StartFile switch
        {
            "binary" => "preview.dat",
            "large" => "preview.log",
            _ => "ModePicker.cs",
        };
        var path = Path.Combine(root, fileName);
        var token = _lifetime.Token;
        switch (StartFile)
        {
            case "binary":
                await File.WriteAllBytesAsync(path, new byte[] { 0, 1, 2, 0, 255 }, token);
                break;
            case "large":
                await using (var file = File.Create(path))
                {
                    file.SetLength(2 * 1024 * 1024 + 1);
                }
                break;
            case "usages":
                await File.WriteAllTextAsync(path, PreviewCode, token);
                var companion = Path.Combine(root, "ComposerView.cs");
                await File.WriteAllTextAsync(companion, """
                    namespace Parley.Desktop;

                    internal sealed class ComposerView
                    {
                        public string PlanLabel() => ModePicker.Label(true);
                        public string ManualLabel() => ModePicker.Label(false);
                    }
                    """, token);
                break;
            default:
                await File.WriteAllTextAsync(path, PreviewCode, token);
                break;
        }

        var reference = new ChatFileLink(fileName, 1);
        await FilePane.OpenReferenceAsync(reference, this);
        if (StartFile is "dirty" or "changed")
        {
            FilePane.EditPreviewFixture();
        }
        if (StartFile == "changed")
        {
            await File.AppendAllTextAsync(path, "\n// Updated on disk.\n", token);
        }
    }

    private async Task SeedPreviewChangesAsync(ProjectChat chat)
    {
        if (!chat.WorktreeAvailable)
        {
            return;
        }

        var root = chat.WorkingDirectory;
        var token = _lifetime.Token;
        var readme = Path.Combine(root, "README.md");
        var file = Path.Combine(root, "ModePicker.cs");
        var oldFile = Path.Combine(root, "old-notes.md");
        var added = Path.Combine(root, "composer-notes.md");
        await File.WriteAllTextAsync(readme, "# Parley Desktop\n\nPreview the updated composer.\n", token);
        await File.WriteAllTextAsync(file, PreviewCode, token);
        await File.WriteAllTextAsync(added, "# Composer notes\n\nThe permission mode appears in the footer.\n", token);
        File.Delete(oldFile);
    }

    private async Task ShowPreviewDialogAsync(string key)
    {
        switch (key)
        {
            case "palette":
                await ShowPaletteAsync(projectsOnly: false);
                break;
            case "history":
                await ShowHistoryAsync();
                break;
            case "newwt":
                await ShowNewWorktreeAsync(Project?.Root);
                break;
            case "review":
                await ReviewWorktreeAsync();
                break;
            case "preset":
                if (Chat is { } presetChat)
                {
                    await SavePresetAsync(presetChat);
                }
                break;
            case "sendctx" or "returnctx":
                await ShowPreviewHandoffAsync(returnResult: key == "returnctx");
                break;
            case "cli":
                var title = UiText.Get("AccountLogin");
                var action = (title, ProviderAccountAction.Login);
                var cli = new CliAccountDialog(_processes, action, (_, _) => Task.FromResult(0)) { Preview = true };
                await cli.ShowDialog(this);
                break;
            case "whatsnew":
                var release = ("0.14.2", "## Workspace\n\n- Open two chats in split view.\n- Inspect worktree changes and agent activity.");
                var notes = new WhatsNewWindow(release, () => ShowPreviewToast("update"));
                await notes.ShowDialog(this);
                break;
            default:
                await ShowPreviewConfirmationAsync(key);
                break;
        }
    }

    private async Task ShowPreviewHandoffAsync(bool returnResult)
    {
        if (Project is not { } project || Chat is not { } chat)
        {
            return;
        }

        string[] messages = ["User: Review the composer changes.", "Assistant: The new layout keeps each chat's draft independent."];
        SavedSession[] targets = [new SavedSession(Guid.NewGuid(), chat.Session.Profile, DateTimeOffset.UtcNow) { Title = "Plan the redesign" }];
        var profiles = _workspace.ProfilesFor(project).ToArray();
        var dialog = new ContextHandoffDialog((messages, targets, profiles), (returnResult, _ => false),
            (_, _, _) => Task.FromResult("The composer review is ready."));
        await dialog.ShowDialog(this);
    }

    private async Task ShowPreviewConfirmationAsync(string key)
    {
        var resources = key switch
        {
            "c:bypass" => ("ModeBypassPermissions", UiText.Get("BypassPermissionsConfirmation"), "Approve"),
            "c:removeWorktree" => ("RemoveWorktree", UiText.Format("RemoveWorktreeConfirmation", Chat?.WorkingDirectory ?? string.Empty), "RemoveWorktree"),
            "c:closeRunning" => ("CloseRunningChat", UiText.Get("CloseRunningChatMessage"), "CloseTab"),
            "c:mcpAllow" => ("McpServers", UiText.Format("AllowMcpMessage", "docs, everything"), "Approve"),
            "c:removeProject" => ("RemoveProject", UiText.Get("PreviewRemoveProject"), "RemoveProject"),
            "c:deleteChat" => ("DeleteChat", UiText.Format("DeleteChatConfirm", UiText.Get("PreviewShowcaseChatTitle")), "DeleteChat"),
            "c:deleteProfile" => ("RemoveProfile", UiText.Format("RemoveProfileConfirmation", "Claude Code"), "Delete"),
            _ => default,
        };
        if (resources.Item1 is not { } title)
        {
            return;
        }

        var text = (UiText.Get(title), resources.Item2);
        var accept = UiText.Get(resources.Item3);
        var cancel = UiText.Get(key == "c:mcpAllow" ? "SkipMcp" : "CancelAction");
        if (key == "c:mcpAllow")
        {
            await ChoiceDialog.ShowAsync(this, text, accept, cancel);
        }
        else
        {
            await ChoiceDialog.ShowDangerAsync(this, text, accept, cancel);
        }
    }

    private void ShowPreviewToast(string key)
    {
        var title = key switch
        {
            "input" => (ToastLevel.Warning, UiText.Get("ToastNeedsInput")),
            "ready" => (ToastLevel.Success, UiText.Format("ToastReplyReady", "Review the composer")),
            "error" => (ToastLevel.Error, UiText.Get("ToastChatFailed")),
            "update" => (ToastLevel.Info, UiText.Get("UpdateAvailable")),
            "saved" => (ToastLevel.Success, UiText.Get("PreferencesSaved")),
            "copyxml" => (ToastLevel.Success, UiText.Get("UsageCopied")),
            "ctxready" => (ToastLevel.Info, UiText.Get("ToastContextPrepared")),
            "errws" => (ToastLevel.Error, UiText.Get("WorkspaceFailure")),
            _ => default,
        };
        if (title.Item2 is { } heading)
        {
            var toast = new Toast(title.Item1, heading);
            ShowToast(toast);
        }
    }

    private async Task SeedPreviewRepositoryAsync(string root)
    {
        var git = _worktrees.Commands;
        var token = _lifetime.Token;
        if (await git.ReadAsync(root, ["init", "-q", "-b", "main"], token) is not null)
        {
            await git.ReadAsync(root, ["config", "--local", "user.name", "Parley Preview"], token);
            await git.ReadAsync(root, ["config", "--local", "user.email", "preview@example.invalid"], token);
            await git.ReadAsync(root, ["config", "--local", "commit.gpgSign", "false"], token);
            var oldFile = Path.Combine(root, "old-notes.md");
            var modePicker = Path.Combine(root, "ModePicker.cs");
            await File.WriteAllTextAsync(oldFile, "# Composer draft\n", token);
            await File.WriteAllTextAsync(modePicker, "namespace Parley.Desktop;\n\ninternal static class ModePicker { }\n", token);
            await git.ReadAsync(root, ["add", "--", "README.md", "old-notes.md", "ModePicker.cs"], token);
            var commit = await git.ReadAsync(root, ["commit", "-qm", "added preview project"], token);
            _previewRepositoryReady = commit is not null;
        }
    }

    private const string PreviewCode = """
        namespace Parley.Desktop;

        internal static class ModePicker
        {
            public static string Label(bool planning)
            {
                return planning ? "Plan mode" : "Manual";
            }
        }
        """;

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
