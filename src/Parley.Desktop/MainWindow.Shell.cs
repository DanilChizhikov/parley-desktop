using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private const double MacTitleInset = 82;

    private bool _sidebarCollapsed;

    internal void ShowFromTray()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
    }

    internal void StartNewChatFromTray()
    {
        ShowFromTray();
        if (_personalDotMode)
            _personalDot.NewConversation();
        else
            RunAsync(NewSessionAsync);
    }

    private void BindShell()
    {
        ConfigureChrome();
        LineIcon.Label(WorkspaceRailButton, UiText.Get("WorkspaceScreen"));
        LineIcon.Label(AgentsRailButton, UiText.Get("AgentGraph"));
        LineIcon.Label(HelpRailButton, UiText.Get("Help"));
        LineIcon.Label(PreferencesRailButton, UiText.Get("Preferences"));
        LineIcon.Label(FilterProjectsButton, UiText.Get("FilterProjects"));
        AttentionLabel.Text = UiText.Get("NeedsAttention");
        SidebarAgentsLabel.Text = UiText.Get("Agents");
        EmptySidebarLabel.Text = UiText.Get("EmptySidebar");
        EmptySidebarAction.Content = UiText.Get("AddProject");
        PreferencesShortcutLabel.Text = OperatingSystem.IsMacOS() ? "⌘," : "Ctrl+,";
        PreferencesTitle.Text = UiText.Get("Preferences");
        WorkspaceRailButton.Click += (_, _) => ShowWorkspaceScreen();
        AgentsRailButton.Click += (_, _) => ShowAgentGraph();
        SidebarAgentsButton.Click += (_, _) => ShowAgentGraph();
        PreferencesRailButton.Click += (_, _) => OpenSettings(SettingsCategory.Appearance);
        HelpRailButton.Click += (_, _) => OpenSettings(SettingsCategory.Shortcuts);
        AttentionButton.Click += (_, _) => ToggleAttentionFilter();
        FilterProjectsButton.Click += (_, _) => ToggleAttentionFilter();
        EmptySidebarAction.Click += (_, _) => RunAsync(AddProjectAsync);
        ProjectPreferencesItem.Header = UiText.Get("SettingsProject");
        ProjectPreferencesItem.Click += (_, _) => OpenSettings(SettingsCategory.Project);
        OpenProjectFolderItem.Header = UiText.Get("OpenFolder");
        OpenProjectFolderItem.Click += (_, _) =>
        {
            if (Project is { } project)
            {
                RunAsync(() => OpenProjectFolderAsync(project.Root));
            }
        };
        SizeChanged += (_, _) => UpdateShellWidths();
        MainCard.SizeChanged += (_, _) => UpdateCardHeaderDensity();
        FilesTab.SizeChanged += (_, _) => UpdateCardHeaderDensity();
        ChatTab.SizeChanged += (_, _) => UpdateCardHeaderDensity();
        ChatHeaderActions.SizeChanged += (_, _) => UpdateCardHeaderDensity();
        LineIcon.Label(CollapseSidebarButton, UiText.Get("CollapseSidebar"));
        LineIcon.Label(ExpandSidebarButton, UiText.Get("ExpandSidebar"));
        LineIcon.Label(DismissErrorButton, UiText.Get("Dismiss"));
        LineIcon.Label(SendContextButton, UiText.Get("SendContext"));
        LineIcon.Label(McpQuickButton, UiText.Get("DetailsMcp"));
        LineIcon.Label(SkillsQuickButton, UiText.Get("DetailsSkills"));
        LineIcon.Label(PresetQuickButton, UiText.Get("DetailsPresets"));
        ChatAutoApproveLabel.Text = UiText.Get("ChatAutoApprove");
        ChatAutoApproveButton.Click += (_, _) => RunAsync(ToggleChatAutoApprovalAsync);
        CloseSettingsLabel.Text = UiText.Get("BackToWorkspace");
        EmptyStateHint.Text = UiText.Get("EmptyWorkspaceHint");
        EmptyChatHint.Text = UiText.Get("EmptyChatHint");
        CollapseSidebarButton.Click += (_, _) => SetSidebarCollapsed(true);
        ExpandSidebarButton.Click += (_, _) => SetSidebarCollapsed(false);
        DismissErrorButton.Click += (_, _) => WorkspaceError.IsVisible = false;
        McpQuickButton.Click += (_, _) => ShowDetails(ChatDetailsSection.Mcp);
        SkillsQuickButton.Click += (_, _) => ShowDetails(ChatDetailsSection.Skills);
        SendContextButton.Click += (_, _) =>
        {
            if (Chat is { } chat)
            {
                RunAsync(() => ShowContextHandoffAsync(chat));
            }
        };
        AppStatusBar.UsageRequested += () => ShowDetails(ChatDetailsSection.Usage);
    }

    private void ToggleAttentionFilter()
    {
        _attentionOnly = !_attentionOnly;
        AttentionButton.Classes.Set("selected", _attentionOnly);
        FilterProjectsButton.Classes.Set("selected", _attentionOnly);
        RenderWorkspace();
    }

    private void UpdateSidebarCounts()
    {
        var attention = _chats.Values.Count(chat => StatusGlyph.NeedsAttention(chat.Status));
        var running = _chats.Values.Count(chat => chat.IsRunning);
        SidebarNavigation.IsVisible = _workspace.Projects.Count > 0;
        EmptySidebar.IsVisible = !SidebarNavigation.IsVisible;
        AttentionCount.Text = attention.ToString(System.Globalization.CultureInfo.InvariantCulture);
        RunningAgentsCount.Text = UiText.Format("RunningAgentsCount", running);
    }

    private void UpdateShellWidths()
    {
        var compact = Bounds.Width is > 0 and < 1100;
        DotSidebarHost.Width = compact ? 236 : 272;
        if (_personalDotMode && !SettingsView.IsVisible)
        {
            UpdateScreenChrome();
            return;
        }
        if (Bounds.Width is > 0 and < 920 && (IsSplit || _detailsRequested == true))
        {
            _sidebarCollapsed = true;
        }
        SidebarPane.Width = SettingsSidebar.Width = compact ? 236 : 272;
        TitleBar.Classes.Set("compact-window", compact);
        UpdateScreenChrome();
        UpdateDetailsVisibility();
        RenderChatDetails(Chat);
    }

    private void UpdateScreenChrome()
    {
        var preferences = SettingsView.IsVisible;
        var dot = _personalDotMode && !preferences;
        var graph = AgentGraphHost.IsVisible && !preferences && !dot;
        var collapsed = !preferences && (dot ? _dotSidebarCollapsed : _sidebarCollapsed);
        SidebarPane.IsVisible = !preferences && !collapsed && !dot;
        DotSidebarHost.IsVisible = dot && !collapsed;
        DotViewHost.IsVisible = dot;
        DotTitleHost.IsVisible = dot;
        DotStatusHost.IsVisible = dot;
        AppStatusBar.IsVisible = !dot;
        PreviewScenariosButton.IsVisible = !dot && _previewDirectory is not null;
        WorkspaceView.IsVisible = !preferences && !dot;
        WorkspaceMark.IsVisible = WorkspaceHeading.IsVisible = !collapsed;
        CollapseSidebarButton.IsVisible = !preferences && !collapsed;
        ExpandSidebarButton.IsVisible = collapsed;
        SidebarTitleBar.Width = collapsed ? double.NaN : (dot ? DotSidebarHost.Width : SidebarPane.Width) + 44;
        PreferencesTitle.IsVisible = preferences;
        SessionTabsScroll.IsVisible = !preferences && !dot && SessionTabs.Children.Count > 0;
        NewChatActions.IsVisible = !preferences && !dot;
        HistoryButton.IsVisible = ChatDetailsButton.IsVisible = !preferences && !dot && _workspace.Projects.Count > 0;
        WorkspaceRailButton.Classes.Set("selected", !preferences && !graph && !dot);
        PersonalDotRailButton.Classes.Set("selected", dot);
        AgentsRailButton.Classes.Set("selected", graph);
        SidebarAgentsButton.Classes.Set("selected", graph);
        PreferencesRailButton.IsVisible = collapsed;
        UpdateRailButton.IsVisible = collapsed && UpdateButton.IsVisible;
    }

    private void ConfigureChrome()
    {
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 38;
        if (OperatingSystem.IsMacOS())
        {
            SidebarTitleBar.Padding = new Thickness(MacTitleInset, 0, 0, 0);
        }
        else
        {
            TitleActions.Margin = new Thickness(0, 0, 2, 0);
            WindowDecorations = WindowDecorations.BorderOnly;
            WindowCaptionButtons.IsVisible = true;
        }

        WindowDecorationProperties.SetElementRole(TitleBarDrag, WindowDecorationsElementRole.TitleBar);
        WindowDecorationProperties.SetElementRole(SidebarTitleBar, WindowDecorationsElementRole.TitleBar);
        Control[] interactive = [CollapseSidebarButton, ExpandSidebarButton, SessionTabsScroll, NewChatActions, TitleActions];
        for (var index = 0; index < interactive.Length; index++)
        {
            WindowDecorationProperties.SetElementRole(interactive[index], WindowDecorationsElementRole.User);
        }

        TitleBarDrag.DoubleTapped += (_, _) => ToggleMaximized();
        SidebarTitleBar.DoubleTapped += (_, _) => ToggleMaximized();
    }

    private void ToggleMaximized()
    {
        if (OperatingSystem.IsMacOS())
        {
            return;
        }

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void SetSidebarCollapsed(bool collapsed)
    {
        if (_personalDotMode && !SettingsView.IsVisible)
        {
            _dotSidebarCollapsed = collapsed;
            UpdateScreenChrome();
            return;
        }
        _sidebarCollapsed = collapsed;
        if (!collapsed && Bounds.Width is > 0 and < 920 && SidePanel.IsVisible)
        {
            SetChatDetailsOpen(false);
        }
        UpdateScreenChrome();
        if (!collapsed)
        {
            Motion.EnterFromBelow(SidebarPane);
        }
    }

    private void ShowUpdateAvailable(string version)
    {
        UpdateButtonLabel.Text = UiText.Format("RestartForUpdate", version);
        UpdateButton.IsVisible = true;
        LineIcon.Label(UpdateRailButton, UpdateButtonLabel.Text!);
        UpdateRailButton.IsVisible = PreferencesRailButton.IsVisible;
        var toast = new Toast(ToastLevel.Success, UiText.Get("UpdateAvailable"))
        {
            Message = UiText.Format("UpdateAvailableVersion", version),
            ActionLabel = UiText.Get("WhatsNew"),
            Action = ShowWhatsNew
        };
        ShowToast(toast);
    }

    private void ShowWhatsNew()
    {
        if (_preparedUpdate is not { NotesMarkdown.Length: > 0 } update)
        {
            OpenSettings(SettingsCategory.Updates);
            return;
        }

        var release = (update.Version.ToString(), update.NotesMarkdown);
        var dialog = new WhatsNewWindow(release, RestartForUpdate);
        _ = dialog.ShowDialog(this);
    }

    private void ShowToast(Toast toast)
    {
        if (!_closing)
        {
            Toasts.Show(toast);
        }
    }

    private void UpdateCardHeaderDensity()
    {
        var width = MainCard.Bounds.Width;
        var tab = LeadTab.IsVisible ? LeadTab : FilesTab;
        var edge = new Point(tab.Bounds.Width, 0);
        var right = tab.TranslatePoint(edge, MainCard)?.X ?? 0;
        var left = right + 12;
        ProjectHeader.Margin = new Thickness(left, 0, 8, 0);
        var hasSpace = width >= 610;
        McpQuickLabel.IsVisible = SkillsQuickLabel.IsVisible = hasSpace;
        PresetQuickLabel.IsVisible = width >= 700;
        ChatAutoApproveLabel.IsVisible = width >= 770;
        ChatAutoApproveIcon.IsVisible = width >= 455;
        SendContextButton.IsVisible = width >= 545;
        ProjectLocation.IsVisible = width >= 740 && !ReferenceEquals(ProjectPane.SelectedItem, LeadTab);
        ProjectTitle.MaxWidth = Math.Clamp(width - left - ChatHeaderActions.DesiredSize.Width - 16, 0, 220);
    }

    private void RenderStatusBar(WorkspaceProject? project, ProjectChat? chat)
    {
        if (_personalDotMode && !SettingsView.IsVisible)
            return;
        if (SettingsView.IsVisible)
        {
            var settings = new StatusBarModel(ProjectStatus.Idle, UiText.Get("Preferences"))
            {
                Location = PathDisplay.Shorten(WorkspacePaths.SettingsDirectory())
            };
            AppStatusBar.Show(settings);
            return;
        }
        if (project is null || chat is null)
        {
            AppStatusBar.Show(null);
            return;
        }

        var status = chat?.Status ?? ProjectStatus.Idle;
        var starting = chat is { IsRunning: true } && chat.Transcript.Lines.Count == 0;
        var text = StatusBarFormatter.StatusText(status, starting);
        if (chat is { IsRunning: false, BackgroundTasks.Count: > 0 and var background })
        {
            text = background == 1 ? UiText.Get("BackgroundTaskRunning") : UiText.Format("BackgroundTasksRunning", background);
        }

        var directory = chat is { WorktreeAvailable: true } ? chat.WorkingDirectory : project.Root;
        var location = PathDisplay.Shorten(directory);
        var profile = chat?.Session.Profile ?? ComposerProfile;
        var usage = chat?.Transcript.Usage;
        string? tokens = null;
        string? context = null;
        var warning = false;
        string? details = null;
        if (usage is not null && usage.Input + usage.Output > 0)
        {
            tokens = StatusBarFormatter.TokenSummary(usage.Input + usage.CacheRead + usage.CacheWrite, usage.Output);
        }

        if (usage?.Context is { WindowTokens: > 0 } window)
        {
            (context, warning) = StatusBarFormatter.Context(window.UsedTokens, window.WindowTokens);
            var format = UiText.Get("ContextUsed");
            details = string.Format(System.Globalization.CultureInfo.CurrentCulture, format, window.UsedTokens, window.WindowTokens);
        }

        var model = new StatusBarModel(status, text)
        {
            Account = profile.DisplayName, Provider = profile.Kind, Location = location, Tokens = tokens, Context = context,
            ContextWarning = warning, Details = details, Limits = StatusLimits(project, profile)
        };
        AppStatusBar.Show(model);
    }

    private IReadOnlyList<ProviderLimitSummary> StatusLimits(WorkspaceProject project, BackendProfile current)
    {
        var now = DateTimeOffset.UtcNow;
        var providers = new List<ProviderLimitSummary>(2);
        BackendKind[] kinds = [BackendKind.Claude, BackendKind.Codex];
        var profiles = _workspace.ProfilesFor(project);
        for (var index = 0; index < kinds.Length; index++)
        {
            var kind = kinds[index];
            var candidates = profiles.Where(profile => profile.Kind == kind);
            if (current.Kind == kind)
            {
                candidates = candidates.Prepend(current);
            }
            var report = candidates.Select(_planLimits.Find).FirstOrDefault(limits => limits is { Unavailable: false });
            if (report is null || report.Session is null && report.Weekly is null)
            {
                continue;
            }
            var session = LimitChipText(report.Session, now);
            var weekly = LimitChipText(report.Weekly, now);
            var text = string.Join(" · ", new[] { session, weekly }.OfType<string>());
            var primary = report.Session ?? report.Weekly;
            providers.Add(new ProviderLimitSummary(kind, text, 1 - LimitRemaining(primary, now) / 100d));
        }
        return providers;
    }

    private static string? LimitChipText(PlanLimitWindow? limit, DateTimeOffset now)
    {
        if (limit is null)
        {
            return null;
        }
        var display = $"{100 - LimitRemaining(limit, now):0}%";
        return limit.ResetsAt is { } date && date > now
            ? $"{display} · {Parley.Desktop.Chat.Presentation.DurationText.Until(date - now)}" : display;
    }

    private void UpdateDetailCounts(ProjectChat? chat)
    {
        var transcript = chat?.Transcript;
        var todos = transcript?.Todos ?? [];
        var done = todos.Count(todo => todo.Status == ChatTodoStatus.Completed);
        DetailsProgress.Text = DetailsTabs.Selected == ChatDetailsSection.Todos && todos.Count > 0
            ? UiText.Format("TodosProgress", done, todos.Count)
            : DetailsTabs.Selected == ChatDetailsSection.Usage && chat is not null ? UiText.Get("UsageScope") : null;
        var tasks = (chat?.IsRunning == true ? 1 : 0) + (chat?.QueuedCount ?? 0) + (chat?.BackgroundTasks.Count ?? 0);
        DetailsTabs.SetCount(ChatDetailsSection.Tasks, tasks == 0 ? null : tasks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var agents = chat is null ? 0 : CountRelatedChats(chat);
        DetailsTabs.SetCount(ChatDetailsSection.Agents, agents == 0 ? null : agents.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var servers = chat?.Configuration.Servers ?? [];
        var disabledServers = chat?.Session.Options.DisabledServers ?? [];
        var enabledServers = servers.Count(name => !disabledServers.Contains(name, StringComparer.Ordinal));
        var connected = chat?.McpStatuses.Values.Count(server => server.State == McpServerState.Ready) ?? 0;
        var mcp = servers.Count == 0 ? null : chat?.McpStatuses.Count > 0 ? $"{connected}/{enabledServers}" : enabledServers.ToString(System.Globalization.CultureInfo.InvariantCulture);
        DetailsTabs.SetCount(ChatDetailsSection.Mcp, mcp);
        var skills = chat?.Configuration.Skills.Skills ?? [];
        var disabledSkills = chat?.Session.Options.DisabledSkills ?? [];
        var enabledSkills = skills.Count(skill => !disabledSkills.Contains(skill.Name, StringComparer.Ordinal));
        var claudeSkills = chat is not null && (chat.Session.NextProfile ?? chat.Session.Profile).Kind == BackendKind.Claude
            ? chat.Configuration.ClaudeSkills.Count : 0;
        enabledSkills += claudeSkills == 0 ? 0 : chat!.EnabledClaudeSkills.Count;
        var listedSkills = skills.Count + claudeSkills;
        DetailsTabs.SetCount(ChatDetailsSection.Skills, listedSkills == 0 ? null : enabledSkills.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var usage = transcript?.Usage;
        var total = usage is null ? 0 : usage.Input + usage.Output + usage.CacheRead + usage.CacheWrite;
        DetailsTabs.SetCount(ChatDetailsSection.Usage, total == 0 ? null : StatusBarFormatter.Tokens(total));
        McpQuickLabel.Text = mcp is null ? UiText.Get("McpShort") : $"{UiText.Get("McpShort")} {mcp}";
        SkillsQuickLabel.Text = listedSkills == 0 ? UiText.Get("SkillsShort") : $"{UiText.Get("SkillsShort")} {enabledSkills}";
        McpQuickButton.IsEnabled = chat is not null;
        SkillsQuickButton.IsEnabled = chat is not null;
        SendContextButton.IsEnabled = chat is not null && !_busyVisible;
        RenderPresetLabel(chat);
        RenderChatAutoApproval(chat);
    }

    private int CountRelatedChats(ProjectChat chat)
    {
        var sessions = Project?.Sessions ?? [];
        var count = 0;
        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (session.ParentChat == chat.Session.Id || session.Id == chat.Session.ParentChat)
            {
                count++;
            }
        }

        return count;
    }

    private void NotifyChatStatus(ProjectChat chat, ProjectStatus previous)
    {
        var shown = ReferenceEquals(chat, Chat) && IsActive;
        if (chat.Status == ProjectStatus.Idle && chat.Session.ParentChat is { } parent && _leadRuns.ContainsKey(parent))
        {
            return;
        }
        if (shown || previous == chat.Status)
        {
            return;
        }

        var session = _workspace.Find(chat.Root)?.Sessions.FirstOrDefault(saved => saved.Id == chat.Session.Id);
        var title = session is null ? UiText.Get("NewChat") : CommandPaletteIndex.SessionLabel(session);
        var root = chat.Root;
        var id = chat.Session.Id;
        Action open = () => RunAsync(() => SelectSessionAsync(root, id));
        var toast = chat.Status switch
        {
            ProjectStatus.NeedsInput => new Toast(ToastLevel.Warning, UiText.Get("ToastNeedsInput")) { Message = title },
            ProjectStatus.Idle when previous == ProjectStatus.Running => new Toast(ToastLevel.Success, UiText.Format("ToastReplyReady", title)),
            ProjectStatus.Error => new Toast(ToastLevel.Error, UiText.Get("ToastChatFailed")) { Message = title },
            _ => null,
        };
        if (toast is not null)
        {
            var actionable = toast with { ActionLabel = UiText.Get("OpenChat"), Action = open };
            ShowToast(actionable);
        }
    }
}
