using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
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
    private const double MacTrafficLightWidth = 78;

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
        RunAsync(NewSessionAsync);
    }

    private void BindShell()
    {
        ConfigureChrome();
        LineIcon.Label(CollapseSidebarButton, UiText.Get("CollapseSidebar"));
        LineIcon.Label(ExpandSidebarButton, UiText.Get("ExpandSidebar"));
        LineIcon.Label(DismissErrorButton, UiText.Get("Dismiss"));
        LineIcon.Label(SendContextButton, UiText.Get("SendContext"));
        LineIcon.Label(McpQuickButton, UiText.Get("DetailsMcp"));
        LineIcon.Label(SkillsQuickButton, UiText.Get("DetailsSkills"));
        LineIcon.Label(PresetQuickButton, UiText.Get("DetailsPresets"));
        CloseSettingsLabel.Text = UiText.Get("BackToWorkspace");
        EmptyStateHint.Text = UiText.Get("EmptyWorkspaceHint");
        EmptyChatHint.Text = UiText.Get("EmptyChatHint");
        WhatsNewItem.Header = UiText.Get("WhatsNew");
        RestartToUpdateItem.Header = UiText.Get("RestartToUpdate");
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
        RestartToUpdateItem.Click += (_, _) => RestartForUpdate();
        WhatsNewItem.Click += (_, _) => ShowWhatsNew();
        AppStatusBar.UsageRequested += () => ShowDetails(ChatDetailsSection.Usage);
        AppStatusBar.LimitsRequested += () => ShowDetails(ChatDetailsSection.Usage);
        RenderEmptyChatTips();
        BindPresets();
    }

    private void ConfigureChrome()
    {
        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 36;
            TrafficLightPad.Width = MacTrafficLightWidth;
        }
        else if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 36;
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
        _sidebarCollapsed = collapsed;
        SidebarPane.IsVisible = !collapsed;
        ExpandSidebarButton.IsVisible = collapsed;
        CollapsedTrafficLightPad.Width = collapsed && OperatingSystem.IsMacOS() ? MacTrafficLightWidth : 0;
        if (!collapsed)
        {
            Motion.EnterFromBelow(SidebarPane);
        }
    }

    private void ShowUpdateAvailable(string version)
    {
        UpdateButtonLabel.Text = UiText.Format("RestartForUpdate", version);
        UpdateButton.IsVisible = true;
        TitleUpdateLabel.Text = UiText.Get("UpdateAvailable");
        ToolTip.SetTip(TitleUpdateButton, UiText.Format("UpdateAvailableVersion", version));
        TitleUpdateButton.IsVisible = true;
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

        var window = new WhatsNewWindow((update.Version.ToString(), update.NotesMarkdown), RestartForUpdate)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.Show(this);
    }

    private void ShowToast(Toast toast)
    {
        if (!_closing)
        {
            Toasts.Show(toast);
        }
    }

    private void RenderEmptyChatTips()
    {
        var primary = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        (string Key, string Text)[] tips =
        [
            ("@", UiText.Get("TipMention")),
            ("/", UiText.Get("TipCommands")),
            (primary + "K", UiText.Get("TipPalette")),
            ("⇧ Enter", UiText.Get("TipNewLine")),
        ];
        EmptyChatTips.Children.Clear();
        for (var index = 0; index < tips.Length; index++)
        {
            var tip = tips[index];
            var key = new TextBlock { Text = tip.Key };
            var keycap = new Border { Child = key, HorizontalAlignment = HorizontalAlignment.Right };
            keycap.Classes.Add("keycap");
            var text = Typography.Text(tip.Text, "muted small");
            Grid.SetColumn(text, 1);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("64,*"), ColumnSpacing = 10, Children = { keycap, text } };
            EmptyChatTips.Children.Add(row);
        }
    }

    private void RenderStatusBar(WorkspaceProject? project, ProjectChat? chat)
    {
        if (project is null)
        {
            AppStatusBar.Show(null);
            return;
        }

        var status = chat?.Status ?? ProjectStatus.Idle;
        var starting = chat is { IsRunning: true } && chat.Transcript.Lines.Count == 0;
        var text = StatusBarFormatter.StatusText(status, starting);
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
            if (usage.Cost is { } cost)
            {
                tokens += " · " + Parley.Desktop.Chat.Usage.CostText.Format(cost.Amount, cost.Estimated);
            }
        }

        if (usage?.Context is { WindowTokens: > 0 } window)
        {
            (context, warning) = StatusBarFormatter.Context(window.UsedTokens, window.WindowTokens);
            var format = UiText.Get("ContextUsed");
            details = string.Format(System.Globalization.CultureInfo.CurrentCulture, format, window.UsedTokens, window.WindowTokens);
        }

        var model = new StatusBarModel(status, text)
        {
            Account = profile.DisplayName, Location = location, Tokens = tokens, Context = context,
            ContextWarning = warning, Details = details
        };
        AppStatusBar.Show(model);
    }

    private void UpdateDetailCounts(ProjectChat? chat)
    {
        var transcript = chat?.Transcript;
        var todos = transcript?.Todos ?? [];
        var done = todos.Count(todo => todo.Status == ChatTodoStatus.Completed);
        DetailsTabs.SetCount(ChatDetailsSection.Todos, todos.Count == 0 ? null : $"{done}/{todos.Count}");
        var tasks = (chat?.IsRunning == true ? 1 : 0) + (chat?.QueuedCount ?? 0);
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
        DetailsTabs.SetCount(ChatDetailsSection.Skills, skills.Count == 0 ? null : enabledSkills.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var usage = transcript?.Usage;
        var total = usage is null ? 0 : usage.Input + usage.Output + usage.CacheRead + usage.CacheWrite;
        DetailsTabs.SetCount(ChatDetailsSection.Usage, total == 0 ? null : StatusBarFormatter.Tokens(total));
        McpQuickLabel.Text = mcp is null ? UiText.Get("McpShort") : $"{UiText.Get("McpShort")} {mcp}";
        SkillsQuickLabel.Text = skills.Count == 0 ? UiText.Get("SkillsShort") : $"{UiText.Get("SkillsShort")} {enabledSkills}";
        McpQuickButton.IsEnabled = chat is not null;
        SkillsQuickButton.IsEnabled = chat is not null;
        SendContextButton.IsEnabled = chat is not null && !_busyVisible;
        RenderPresetLabel(chat);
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
