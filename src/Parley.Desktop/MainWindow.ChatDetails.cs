using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Parley.Desktop.Shell;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using System.Globalization;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Chat.Usage;
using Parley.Desktop.Chat.Presentation;
using Avalonia;
using Avalonia.Controls.Primitives;
using System.Diagnostics;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private static readonly ChatDetailsSection[] DetailsSections =
    [
        ChatDetailsSection.Todos, ChatDetailsSection.Plan, ChatDetailsSection.Tasks, ChatDetailsSection.Agents,
        ChatDetailsSection.Changes, ChatDetailsSection.Mcp, ChatDetailsSection.Skills, ChatDetailsSection.Usage
    ];

    private (Guid Id, ChatDetailsSection Section, string State)? _renderedDetails;
    private string? _selectedAgent;
    private PlanLimitsReported? _limitsSeen;
    private DateTimeOffset? _limitsUpdatedAt;
    private bool _usageTurnsExpanded;
    private bool _largeResultsExpanded;
    private bool? _detailsRequested;
    private bool _resizingDetails;

    private void BindChatDetails()
    {
        LineIcon.Label(ChatDetailsButton, UiText.Get("ChatDetails"));
        LineIcon.Label(CloseDetailsButton, UiText.Get("CloseDetails"));
        WorkspaceView.SizeChanged += (_, _) => FitDetailsWidth();
        SidePanelSplitter.AddHandler(Thumb.DragStartedEvent, (_, _) => _resizingDetails = true, RoutingStrategies.Bubble, true);
        SidePanelSplitter.AddHandler(Thumb.DragCompletedEvent, (_, _) =>
        {
            _resizingDetails = false;
            SaveDetailsWidth();
        }, RoutingStrategies.Bubble, true);
        SidePanelSplitter.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                SaveDetailsWidth();
            }
        };
        SidePanelSplitter.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 2 && e.GetCurrentPoint(SidePanelSplitter).Properties.IsLeftButtonPressed)
            {
                e.Handled = true;
                SaveDetailsWidth(reset: true);
            }
        }, RoutingStrategies.Tunnel);
        DetailsTabs.SetSections(DetailsSections);
        DetailsTabs.SectionSelected += _ =>
        {
            FitDetailsWidth();
            ChatDetailsSearch.Text = null;
            if (DetailsTabs.Selected == ChatDetailsSection.Changes)
            {
                RefreshWorktreeChanges(Chat, invalidate: true);
            }
            RenderChatDetails(Chat, force: true);
            Motion.FadeIn(ChatDetailsContent);
        };
        ChatDetailsSearch.PlaceholderText = UiText.Get("FilterItems");
        ChatDetailsButton.Click += (_, _) =>
        {
            ShowWorkspaceScreen();
            ProjectPane.SelectedItem = ChatTab;
            SetChatDetailsOpen(!SidePanel.IsVisible);
        };
        CloseDetailsButton.Click += (_, _) => SetChatDetailsOpen(false);
        var limits = new Flyout { Placement = PlacementMode.TopEdgeAlignedRight };
        limits.Opening += (_, _) => OpenLimits(limits);
        UsageStatusButton.Flyout = limits;
        ChatDetailsSearch.TextChanged += (_, _) => RenderChatDetails(Chat, force: true);
    }

    private void ShowDetails(ChatDetailsSection section)
    {
        DetailsTabs.Select(section, notify: false);
        ChatDetailsSearch.Text = null;
        if (section == ChatDetailsSection.Changes)
        {
            RefreshWorktreeChanges(Chat, invalidate: true);
        }
        SetChatDetailsOpen(true, explicitSection: true);
    }

    private void SetChatDetailsOpen(bool open, bool explicitSection = false)
    {
        if (open && !explicitSection && !SidePanel.IsVisible && PlanIndicator.IsVisible)
            DetailsTabs.Select(ChatDetailsSection.Plan, notify: false);
        _detailsRequested = open;
        if (open && Bounds.Width is > 0 and < 920 && !_sidebarCollapsed)
        {
            SetSidebarCollapsed(true);
        }
        UpdateDetailsVisibility();
        RenderChatDetails(Chat, force: true);
    }

    private void UpdateDetailsVisibility()
    {
        var open = !AgentGraphHost.IsVisible && !ReferenceEquals(ProjectPane.SelectedItem, LeadTab) && Project is not null &&
            (_detailsRequested ?? (Bounds.Width == 0 || Bounds.Width >= (IsSplit ? 1220 : 920)));
        var opening = open && !SidePanel.IsVisible;
        SidePanel.IsVisible = open;
        SidePanelSplitter.IsVisible = open;
        FitDetailsWidth();
        ChatDetailsButton.Classes.Set("selected", open);
        if (opening)
        {
            Motion.EnterFromRight(SidePanel);
        }
    }

    private void FitDetailsWidth()
    {
        var column = WorkspaceView.ColumnDefinitions[2];
        var overlay = SidePanel.IsVisible && DetailsTabs.Selected == ChatDetailsSection.Plan &&
            WorkspaceView.Bounds.Width > 0 && WorkspaceView.Bounds.Width < (IsSplit ? 826 : 666);
        Grid.SetColumn(SidePanel, overlay ? 0 : 2);
        SidePanel.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        SidePanel.Width = overlay ? Math.Clamp(WorkspaceView.Bounds.Width - 6, 0, 360) : double.NaN;
        SidePanel.Classes.Set("plan-overlay", overlay);
        SidePanelSplitter.IsVisible = SidePanel.IsVisible && !overlay;
        if (!SidePanel.IsVisible || overlay)
        {
            column.MinWidth = 0;
            column.Width = new GridLength(0);
            return;
        }

        if (_resizingDetails)
        {
            return;
        }

        const double inset = 6;
        var available = WorkspaceView.Bounds.Width - (IsSplit ? 560 : 400) - inset;
        var maximum = Math.Clamp(available, 260, 560);
        var preferred = _workspace.Preferences.SidePanelWidth;
        if (preferred <= 0)
        {
            var key = Bounds.Width is > 0 and < 1100 ? "ParleyCompactSidePanelWidth" : "ParleySidePanelWidth";
            preferred = (double)this.FindResource(key)!;
        }

        column.MinWidth = 260 + inset;
        column.MaxWidth = maximum + inset;
        column.Width = new GridLength(Math.Clamp(preferred, 260, maximum) + inset);
    }

    private async void SaveDetailsWidth(bool reset = false)
    {
        var width = reset ? 0 : WorkspaceView.ColumnDefinitions[2].Width.Value - 6;
        if (_closing || !SidePanel.IsVisible || width == _workspace.Preferences.SidePanelWidth)
        {
            return;
        }

        var preferences = _workspace.Preferences with { SidePanelWidth = width };
        _workspace = _workspace with { Preferences = preferences };
        FitDetailsWidth();
        try
        {
            await _store.UpdateAsync(state => state with
            {
                Preferences = state.Preferences with { SidePanelWidth = width }
            }, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            var message = UiText.Get("WorkspaceFailure");
            var toast = new Toast(ToastLevel.Error, message);
            ShowToast(toast);
        }
    }

    private void RenderChatDetails(ProjectChat? chat, bool force = false)
    {
        var pendingPlan = HasPlanReview(chat);
        var badge = pendingPlan && (!SidePanel.IsVisible || DetailsTabs.Selected != ChatDetailsSection.Plan);
        PlanIndicator.IsVisible = badge;
        DetailsTabs.SetCount(ChatDetailsSection.Plan, badge ? "1" : null);
        if (!SidePanel.IsVisible || DetailsTabs.Selected != ChatDetailsSection.Plan || !pendingPlan)
        {
            PlanActions.Children.Clear();
            PlanActions.IsVisible = false;
        }

        UpdateDetailCounts(chat);
        RenderReviewBadge(chat);
        if (!SidePanel.IsVisible)
        {
            return;
        }

        var section = DetailsTabs.Selected;
        DetailsTitle.Text = UiText.Get("Details" + section);
        ChatDetailsSearch.IsVisible = section is ChatDetailsSection.Mcp or ChatDetailsSection.Skills;
        if (chat is null)
        {
            DetailsActions.Children.Clear();
            ChatDetailsContent.Children.Clear();
            ChatDetailsContent.Children.Add(EmptyDetail(IconGeometry.Chat, UiText.Get("EmptyDetails")));
            _renderedDetails = null;
            return;
        }

        var transcript = chat.Transcript;
        var options = chat.Session.Options;
        var state = section switch
        {
            ChatDetailsSection.Todos => transcript.TodoRevision.ToString(CultureInfo.InvariantCulture),
            ChatDetailsSection.Plan => $"{ComposerMode}:{chat.CanSend}:{chat.Approval?.Call.Id}:{pendingPlan}:{transcript.LatestPlanIsModeResponse}:{transcript.LatestPlan}",
            ChatDetailsSection.Tasks => $"{chat.Status}:{chat.QueuedCount}:{transcript.Progress}:{AgentRevision(transcript)}:{BackgroundRevision(chat)}",
            ChatDetailsSection.Agents => DelegationDetailsState(chat) + ":" + AgentRevision(transcript),
            ChatDetailsSection.Changes => $"{_worktreeChanges?.Review?.Tree}:{_changesCancellation is not null}:{chat.Session.AutoMerge}",
            ChatDetailsSection.Mcp => chat.Configuration.McpSnapshot?.Revision + "|" + chat.Configuration.McpError +
                "|" + string.Join(',', chat.McpStatuses.Values.Select(status => status.ToString())) + "|" + string.Join(',', options.DisabledServers),
            ChatDetailsSection.Skills => string.Join(',', chat.Configuration.Skills.Skills) +
                "|" + string.Join(',', chat.Configuration.ClaudeSkills) + "|" + string.Join(',', options.DisabledClaudeSkills) +
                "|" + chat.HasStarted + "|" + ChatProfile(chat).Kind +
                "|" + string.Join(',', options.DisabledSkills) + "|" + string.Join(',', options.AutoSkills) +
                "|" + string.Join(',', chat.Session.PendingAutoSkills?.Select(skill => skill.Id) ?? []),
            ChatDetailsSection.Usage => $"{transcript.Usage.Input}:{transcript.Usage.Output}:{transcript.Usage.Context}:{transcript.Usage.Limits}:{transcript.Usage.Reasoning}:{transcript.Usage.CacheRead}:{transcript.Usage.CacheWrite}:{transcript.Usage.ToolRevision}",
            _ => string.Empty
        };
        var signature = (chat.Session.Id, section, state ?? string.Empty);
        if (!force && _renderedDetails == signature)
        {
            return;
        }

        _renderedDetails = signature;
        DetailsActions.Children.Clear();
        var controls = ChatDetailsContent.Children;
        controls.Clear();
        ChatDetailsContent.Spacing = section == ChatDetailsSection.Usage ? 12 : 8;
        switch (section)
        {
            case ChatDetailsSection.Todos:
                RenderTodos(transcript.Todos);
                break;
            case ChatDetailsSection.Plan:
                RenderPlan(chat);
                break;
            case ChatDetailsSection.Tasks:
                RenderTasks(chat);
                break;
            case ChatDetailsSection.Agents:
                RenderAgents(chat);
                break;
            case ChatDetailsSection.Changes:
                RenderChanges(chat);
                break;
            case ChatDetailsSection.Mcp:
                RenderMcp(chat, options);
                break;
            case ChatDetailsSection.Skills:
                RenderSkills(chat, options);
                break;
            case ChatDetailsSection.Usage:
                RenderUsage(chat, transcript.Usage);
                break;
        }

        if (controls.Count == 0)
        {
            controls.Add(EmptyDetail(IconGeometry.Inbox, UiText.Get("NoItems")));
        }

        if (section == ChatDetailsSection.Mcp)
        {
            EnsureMcpLibraryLoaded();
        }
    }

    private static string BackgroundRevision(ProjectChat chat) =>
        string.Join('|', chat.BackgroundTasks.Select(task => $"{task.TaskId}:{task.Activity}:{task.ToolUses}"));

    private static string AgentRevision(ChatTranscript transcript)
    {
        var lines = transcript.Lines;
        var revision = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            if (lines[index].Tool is { } call && ToolClassifier.Classify(call.Name) == ToolKind.Agent)
            {
                revision += call.Revision + (int)call.Status + call.Children.Count;
            }
        }

        return $"{lines.Count}:{revision}";
    }

    private void RenderTodos(IReadOnlyList<ChatTodo> todos)
    {
        var controls = ChatDetailsContent.Children;
        if (todos.Count == 0)
        {
            controls.Add(EmptyDetail(IconGeometry.ListTodo, UiText.Get("NoTodos")));
            return;
        }

        var done = todos.Count(todo => todo.Status == ChatTodoStatus.Completed);
        var progress = new ProgressBar { Value = 100d * done / todos.Count, Margin = new Thickness(0, 0, 0, 8) };
        controls.Add(progress);
        var items = Parley.Desktop.Chat.Blocks.TodoListView.Create(todos, showStatus: true);
        controls.Add(items);
    }

    private void RenderPlan(ProjectChat chat)
    {
        var controls = ChatDetailsContent.Children;
        var plan = ReviewText(chat);
        RenderPlanActions(chat);
        if (HasPlanReview(chat) && _proposals.TryGetValue(chat.Transcript, out var proposals))
        {
            controls.Add(proposals.Body);
            return;
        }
        if (!string.IsNullOrWhiteSpace(plan))
        {
            if (HasPlanReview(chat))
                controls.Add(DetailLabel(UiText.Get("ReviewPlan"), "label"));
            else if (chat.Transcript.LatestPlanIsModeResponse)
                controls.Add(DetailLabel(UiText.Get("PlanModeResponse"), "muted"));
            var context = TranscriptContextFor(chat);
            controls.Add(ChatMarkdown.Render(plan, context.OpenFile));
            AddDetailAction(IconGeometry.Copy, UiText.Get("CopyPlan"), () => RunAsync(async () =>
            {
                if (Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(plan);
                    var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("PlanCopied"));
                    ShowToast(toast);
                }
            }), true);
            return;
        }

        controls.Add(EmptyDetail(IconGeometry.Map, UiText.Get("NoPlan")));
        if (chat.CanSend && ComposerMode != PermissionMode.Plan &&
            ComposerModes(ComposerProfile.Kind, chat.WorktreeAvailable, chat.ProjectFolders is not null).Contains(PermissionMode.Plan))
        {
            var planMode = DetailButton("SwitchToPlan", () => ChangeMode(PermissionMode.Plan));
            planMode.HorizontalAlignment = HorizontalAlignment.Center;
            controls.Add(planMode);
        }
    }

    private void RenderTasks(ProjectChat chat)
    {
        var controls = ChatDetailsContent.Children;
        var transcript = chat.Transcript;
        if (chat.IsRunning)
        {
            var progress = transcript.Progress;
            var stage = string.IsNullOrWhiteSpace(progress?.Stage) ? UiText.Get("CurrentRun") : progress.Stage;
            var spinner = new LoadingSpinner { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
            var text = new StackPanel { Spacing = 4, Children = { DetailLabel(stage, "strong") } };
            if (progress?.Fraction is { } fraction && double.IsFinite(fraction))
            {
                text.Children.Add(new ProgressBar { Value = Math.Clamp(fraction, 0d, 1d) * 100 });
            }

            var stop = LineIcon.CompactButton(IconGeometry.Stop, UiText.Get("StopTask"));
            stop.Click += (_, _) => chat.Cancel(false);
            controls.Add(DetailRow(spinner, text, stop));
        }

        var background = chat.BackgroundTasks;
        for (var index = 0; index < background.Count; index++)
        {
            var task = background[index];
            var spinner = new LoadingSpinner { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
            var title = string.IsNullOrWhiteSpace(task.Description) ? task.Kind : task.Description;
            var text = new StackPanel { Spacing = 2, Children = { DetailLabel(title, "strong") } };
            if (!string.IsNullOrWhiteSpace(task.Activity))
            {
                text.Children.Add(DetailLabel(task.Activity));
            }

            controls.Add(DetailRow(spinner, text));
        }

        if (chat.QueuedCount > 0)
        {
            var icon = new LineIcon { Data = IconGeometry.Hourglass, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Top };
            icon.Classes.Add("muted");
            var clear = LineIcon.CompactButton(IconGeometry.Trash, UiText.Get("ClearQueue"));
            clear.Click += (_, _) => chat.ClearQueue();
            controls.Add(DetailRow(icon, DetailLabel(UiText.Format("QueuedCount", chat.QueuedCount)), clear));
        }

        var nodes = AgentGraphBuilder.Build(transcript.Lines, (UiText.Get("MainAgent"), chat.IsRunning));
        var context = TranscriptContextFor(chat);
        for (var index = 1; index < nodes.Count; index++)
        {
            var node = nodes[index];
            Control status = node.Status == ToolRunStatus.Running
                ? new LoadingSpinner { Width = 14, Height = 14 }
                : new LineIcon { Data = node.Status == ToolRunStatus.Done ? IconGeometry.CircleCheck : IconGeometry.CircleX, Width = 15, Height = 15 };
            status.Classes.Add(node.Status switch { ToolRunStatus.Done => "success", ToolRunStatus.Running => "muted", _ => "danger" });
            status.VerticalAlignment = VerticalAlignment.Top;
            status.Margin = new Thickness(0, 2, 0, 0);
            ToolTip.SetTip(status, UiText.Get("ToolStatus" + node.Status));
            var detail = node.LastTool is null
                ? $"{node.Type} · {UiText.Get("ToolStatus" + node.Status)}"
                : $"{node.Type} · {node.LastTool} · {UiText.Get("ToolStatus" + node.Status)}";
            var text = new StackPanel { Spacing = 2, Children = { DetailLabel(node.Title, "strong"), DetailLabel(detail, "caption") } };
            if (!string.IsNullOrWhiteSpace(node.Result))
            {
                text.Children.Add(DetailLabel(ToolText.Line(node.Result, 160), "small muted"));
            }

            var open = LineIcon.CompactButton(IconGeometry.Network, UiText.Get("ShowInAgents"));
            var id = node.Id;
            open.Click += (_, _) =>
            {
                _selectedAgent = id;
                ShowDetails(ChatDetailsSection.Agents);
            };
            controls.Add(DetailRow(status, text, open));
        }

        if (controls.Count == 0)
        {
            controls.Add(EmptyDetail(IconGeometry.Activity, UiText.Get("NoTasks")));
        }
    }

    private void RenderSkills(ProjectChat chat, ChatOptions options)
    {
        var controls = ChatDetailsContent.Children;
        AddDetailAction(IconGeometry.Reload, UiText.Get("ReloadSkills"), () => RunAsync(RefreshChatSkillsAsync));
        AddDetailAction(IconGeometry.Settings, UiText.Get("ManageConfiguration"), () => OpenSettings(SettingsCategory.McpAndSkills));
        var skills = chat.Configuration.Skills.Skills;
        var names = skills.Select(skill => skill.Name).ToArray();
        var claude = ChatProfile(chat).Kind == BackendKind.Claude ? chat.Configuration.ClaudeSkills : [];
        if (claude.Count > 0)
        {
            RenderClaudeSkills(chat, options, claude);
        }

        if (string.IsNullOrWhiteSpace(ChatDetailsSearch.Text))
        {
            controls.Add(SectionHeader(UiText.Get("ChatAutoSkills")));
            if (options.AutoSkills.Count == 0)
            {
                controls.Add(DetailLabel(UiText.Get("AutoSkillsEmpty"), "caption"));
            }

            for (var index = 0; index < options.AutoSkills.Count; index++)
            {
                controls.Add(AutoSkillRow(chat, options.AutoSkills[index]));
            }

            if (skills.Count > 0 && chat.IsWritable)
            {
                controls.Add(AutoSkillAdder(chat, names));
            }
        }

        if (skills.Count == 0)
        {
            if (claude.Count == 0)
            {
                controls.Add(EmptyDetail(IconGeometry.Sparkles, UiText.Get("SkillsEmpty")));
            }

            return;
        }

        controls.Add(SectionHeader(UiText.Get("SkillsInChat"), AllSwitch(chat, names,
            (options.DisabledSkills, disabled => chat.Session.Options with { DisabledSkills = disabled }))));
        var shown = 0;
        for (var index = 0; index < skills.Count; index++)
        {
            var skill = skills[index];
            if (!MatchesDetailsFilter(skill.Name) && !MatchesDetailsFilter(skill.Description ?? string.Empty))
            {
                continue;
            }

            shown++;
            var enabled = !options.DisabledSkills.Contains(skill.Name, StringComparer.Ordinal);
            var toggle = DetailSwitch(enabled, chat.IsWritable);
            toggle.IsCheckedChanged += (_, _) => RunAsync(() =>
            {
                var updated = ToggleName(chat.Session.Options.DisabledSkills, skill.Name, toggle.IsChecked != true);
                return UpdateOptionsAsync(chat, chat.Session.Options with { DisabledSkills = updated });
            });
            var title = new TextBlock { Text = "/" + skill.Name, FontWeight = Avalonia.Media.FontWeight.Medium };
            var text = new StackPanel { Spacing = 2, Children = { title } };
            if (!string.IsNullOrWhiteSpace(skill.Description))
            {
                var description = DetailLabel(skill.Description, "small muted");
                description.MaxLines = 3;
                description.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(description, skill.Description);
                text.Children.Add(description);
            }

            if (!enabled)
            {
                text.Children.Add(DetailLabel(UiText.Get("SkillOffInChat"), "caption"));
            }

            controls.Add(DetailRow(toggle, text));
        }

        if (shown == 0)
        {
            controls.Add(DetailLabel(UiText.Get("NoMatches"), "muted"));
        }

        controls.Add(DetailLabel(UiText.Get("McpRestartHint"), "caption"));
    }

    private Control AutoSkillAdder(ProjectChat chat, string[] names)
    {
        var picker = new ComboBox { ItemsSource = names, PlaceholderText = UiText.Get("ChooseAutoSkill"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var arguments = AutoSkillArguments();
        arguments.Classes.Add("compact");
        var add = LineIcon.CompactButton(IconGeometry.Add, UiText.Get("AutoSkill"));
        add.IsEnabled = false;
        add.Click += (_, _) =>
        {
            if (picker.SelectedItem is string name)
            {
                var invocation = AutoSkillInvocation(name, arguments.Text);
                RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Enqueue(session, invocation)));
            }
        };
        picker.SelectionChanged += (_, _) => add.IsEnabled = picker.SelectedItem is string;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 4, Children = { picker, arguments, add } };
        Grid.SetColumn(arguments, 1);
        Grid.SetColumn(add, 2);
        return row;
    }

    private Control AutoSkillRow(ProjectChat chat, string invocation)
    {
        var name = AutoSkillQueue.SkillName(invocation);
        var queued = chat.Session.PendingAutoSkills?.Any(skill => skill.Name == name) == true;
        var disabled = chat.Session.Options.DisabledSkills.Contains(name, StringComparer.Ordinal);
        var stateKey = disabled ? "AutoSkillDisabled" : queued ? "AutoSkillQueued" : "AutoSkillNotQueued";
        var title = new TextBlock { Text = "/" + name, FontWeight = Avalonia.Media.FontWeight.Medium };
        var state = DetailLabel(UiText.Get(stateKey), "caption");
        var arguments = AutoSkillArguments();
        arguments.Classes.Add("compact");
        arguments.Text = invocation[name.Length..].Trim();
        arguments.IsReadOnly = !chat.IsWritable;
        var save = AutoSkillAction(IconGeometry.Check, UiText.Get("EditAutoSkillArguments"), () =>
        {
            var updated = AutoSkillInvocation(name, arguments.Text);
            RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Edit(session, updated)));
        });
        save.IsVisible = false;
        arguments.TextChanged += (_, _) =>
            save.IsVisible = chat.IsWritable && AutoSkillInvocation(name, arguments.Text) != invocation;
        var queue = AutoSkillAction(queued ? IconGeometry.Skip : IconGeometry.RotateCcw,
            UiText.Get(queued ? "SkipAutoSkill" : "ResumeAutoSkill"), () =>
                RunAsync(() => ChangeChatOptionsAsync(chat, session => queued
                    ? AutoSkillQueue.Skip(session, name) : AutoSkillQueue.Enqueue(session, invocation))));
        queue.IsEnabled = chat.IsWritable && (queued || !disabled);
        var remove = AutoSkillAction(IconGeometry.Close, UiText.Format("RemoveAutoSkill", name),
            () => RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Remove(session, name))));
        remove.IsEnabled = chat.IsWritable;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, queue, remove } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new StackPanel { Children = { title, state } }, actions } };
        Grid.SetColumn(actions, 1);
        var content = new StackPanel { Spacing = 6, Children = { header, arguments } };
        var icon = new LineIcon { Data = queued ? IconGeometry.Zap : IconGeometry.Sparkles, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        icon.Classes.Add(queued ? "warning" : "muted");
        return DetailRow(icon, content);
    }

    private static TextBox AutoSkillArguments()
    {
        var label = UiText.Get("AutoSkillArguments");
        var arguments = new TextBox { PlaceholderText = label };
        AutomationProperties.SetName(arguments, label);
        return arguments;
    }

    private static string AutoSkillInvocation(string name, string? arguments) =>
        string.IsNullOrWhiteSpace(arguments) ? name : name + " " + arguments.Trim();

    private static Button AutoSkillAction(Avalonia.Media.Geometry geometry, string label, Action action)
    {
        var button = LineIcon.CompactButton(geometry, label);
        button.Click += (_, _) => action();
        return button;
    }

    private Control? AllSwitch(ProjectChat chat, IReadOnlyList<string> names,
        (IReadOnlyList<string> Disabled, Func<IReadOnlyList<string>, ChatOptions> Update) configuration)
    {
        if (names.Count < 2)
        {
            return null;
        }

        var disabled = names.Count(name => configuration.Disabled.Contains(name, StringComparer.Ordinal));
        var allOn = disabled == 0;
        var toggle = new CheckBox { Content = UiText.Get("EnableAll"), IsThreeState = true, IsEnabled = chat.IsWritable, MinHeight = 20 };
        toggle.IsChecked = allOn ? true : disabled == names.Count ? false : null;
        toggle.Click += (_, _) => RunAsync(() =>
        {
            var updated = allOn ? configuration.Disabled.Union(names, StringComparer.Ordinal).ToArray()
                : configuration.Disabled.Except(names, StringComparer.Ordinal).ToArray();
            return UpdateOptionsAsync(chat, configuration.Update(updated));
        });
        return toggle;
    }

    private void RenderUsage(ProjectChat chat, ChatUsage usage)
    {
        var controls = ChatDetailsContent.Children;
        if (chat.Session.Profile.Kind is BackendKind.Claude or BackendKind.Codex)
        {
            AddDetailAction(IconGeometry.Reload, UiText.Get("RefreshLimits"), () => RunAsync(() => RefreshPlanLimitsAsync(chat, _lifetime.Token)));
        }

        var total = usage.Input + usage.Output + usage.CacheRead + usage.CacheWrite;
        AddDetailAction(IconGeometry.Copy, UiText.Get("CopyUsage"), () => RunAsync(async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(usage.Export());
                var toast = new Shell.Toast(Shell.ToastLevel.Success, UiText.Get("UsageCopied"));
                ShowToast(toast);
            }
        }), total > 0);
        AddDetailAction(IconGeometry.Download, UiText.Get("ExportUsage"), () => RunAsync(() => ExportUsageAsync(usage)), total > 0);
        if (total == 0 && usage.Context is null && usage.Limits is null)
        {
            controls.Add(EmptyDetail(IconGeometry.Usage, UiText.Get("UsageEmpty")));
            return;
        }

        var stats = new UniformGrid { Columns = 2, Margin = new Thickness(-3) };
        (string Label, long Value)[] values =
        [
            ("InputTokens", usage.Input), ("OutputTokens", usage.Output), ("CacheReadTokens", usage.CacheRead),
            ("CacheWriteTokens", usage.CacheWrite), ("ReasoningTokens", usage.Reasoning), ("PeakContext", usage.PeakContext)
        ];
        for (var index = 0; index < values.Length; index++)
        {
            var stat = DetailParts.Stat(UiText.Get(values[index].Label), Shell.StatusBarFormatter.Tokens(values[index].Value));
            stat.Margin = new Thickness(3);
            ToolTip.SetTip(stat, values[index].Value.ToString("N0", CultureInfo.CurrentCulture));
            stats.Children.Add(stat);
        }

        controls.Add(stats);
        if (usage.Cost is { } cost)
        {
            var label = UiText.Get(cost.Estimated ? "CostEstimated" : "CostReported");
            var amount = CostText.Format(cost.Amount, cost.Estimated);
            var card = DetailParts.Stat(label, amount, inline: true);
            controls.Add(card);
        }

        if (usage.Context is { WindowTokens: > 0 } window)
        {
            var used = 100d * Math.Clamp(window.UsedTokens, 0, window.WindowTokens) / window.WindowTokens;
            var format = UiText.Get("UsageContext");
            var consumed = StatusBarFormatter.Tokens(window.UsedTokens);
            var capacity = StatusBarFormatter.Tokens(window.WindowTokens);
            var detail = string.Format(CultureInfo.CurrentCulture, format, used, consumed, capacity);
            var title = UiText.Get("ContextStatus");
            var brush = used > 80 ? "ParleyWorkingBrush" : "ParleyTextBrush";
            var meter = DetailParts.Meter(title, (used, detail), brush);
            controls.Add(meter);
        }

        if (usage.Limits is { Unavailable: false } limits && (limits.Session != null || limits.Weekly != null))
        {
            var provider = ChatProfile(chat).DisplayName;
            var title = $"{UiText.Get("PlanLimits")} · {provider}";
            var heading = UsageHeading(title);
            controls.Add(heading);
            var now = DateTimeOffset.Now;
            AddLimit("SessionLimit", limits.Session, now);
            AddLimit("WeeklyLimit", limits.Weekly, now);
        }

        var modelRows = new StackPanel { Spacing = 4 };
        foreach (var model in usage.ByModel)
        {
            var tokens = StatusBarFormatter.Tokens(model.Tokens);
            var row = UsageRow(model.Model, tokens, model.Cost);
            modelRows.Children.Add(row);
        }

        if (modelRows.Children.Count > 0)
        {
            var title = UiText.Get("UsageByModel");
            var heading = UsageHeading(title);
            controls.Add(heading);
            controls.Add(modelRows);
        }

        var main = UiText.Get("MainAgent");
        var agents = AgentGraphBuilder.Build(chat.Transcript.Lines, (main, chat.IsRunning));
        if (agents.Count > 1)
        {
            var title = UiText.Get("UsageByAgent");
            var heading = UsageHeading(title);
            controls.Add(heading);
            var agentRows = new StackPanel { Spacing = 4 };
            for (var index = 0; index < agents.Count; index++)
            {
                var calls = UiText.Format("AgentToolCalls", agents[index].ToolCalls);
                var row = UsageRow(agents[index].Title, calls, null);
                agentRows.Children.Add(row);
            }
            controls.Add(agentRows);
        }

        var rows = new StackPanel { Spacing = 4 };
        var turns = usage.Turns.ToArray();
        for (var index = turns.Length - 1; index >= Math.Max(0, turns.Length - 30); index--)
        {
            var turn = turns[index];
            var format = UiText.Get("UsageTurnDetail");
            var detail = turn.MetricsReported
                ? string.Format(CultureInfo.CurrentCulture, format, turn.Input, turn.Output, turn.CacheRead, turn.CacheWrite, turn.Reasoning)
                : UiText.Get("NoTokenUsageReported");
            var tokens = turn.MetricsReported ? StatusBarFormatter.Tokens(turn.Input + turn.Output) : "—";
            var turnCost = usage.TurnCost(turn);
            var prompt = chat.Transcript.TurnTitle(turn.Id) ?? turn.Model;
            var title = $"#{index + 1} {prompt}";
            var row = UsageRow(title, tokens, turnCost);
            var summary = $"{title}\n{turn.Model}\n{detail}";
            ToolTip.SetTip(row, summary);
            rows.Children.Add(row);
            foreach (var call in usage.ToolsFor(turn.Id))
            {
                var tool = ToolUsageLabel(call);
                rows.Children.Add(tool);
            }
        }

        if (rows.Children.Count > 0)
        {
            var section = new Expander { Header = UiText.Get("UsageByTurn"), Content = rows, IsExpanded = _usageTurnsExpanded };
            section.PropertyChanged += (_, args) =>
            {
                if (args.Property == Expander.IsExpandedProperty)
                {
                    _usageTurnsExpanded = section.IsExpanded;
                }
            };
            controls.Add(section);
        }

        var tools = new StackPanel { Spacing = 5 };
        foreach (var item in usage.LargestToolResults)
        {
            tools.Children.Add(ToolUsageLabel(item));
        }

        if (tools.Children.Count > 0)
        {
            var section = new Expander { Header = UiText.Get("LargestToolResults"), Content = tools, IsExpanded = _largeResultsExpanded };
            section.PropertyChanged += (_, args) =>
            {
                if (args.Property == Expander.IsExpandedProperty)
                {
                    _largeResultsExpanded = section.IsExpanded;
                }
            };
            controls.Add(section);
        }
    }

    private static TextBlock UsageHeading(string title)
    {
        var heading = DetailLabel(title.ToUpperInvariant(), "section-label faint");
        heading.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        heading.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(heading, title);
        return heading;
    }

    private static Grid UsageRow(string key, string value, (decimal Amount, bool Estimated)? cost)
    {
        var name = DetailLabel(key, "small");
        name.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        name.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        var amount = DetailLabel(value, "small muted");
        amount.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        Grid.SetColumn(amount, 1);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12, Children = { name, amount } };
        if (cost is { } money)
        {
            var formatted = CostText.Format(money.Amount, money.Estimated);
            var price = DetailLabel(formatted, "small muted");
            Grid.SetColumn(price, 2);
            row.Children.Add(price);
        }
        ToolTip.SetTip(row, key);
        return row;
    }

    private static TextBlock ToolUsageLabel(ChatToolUsage tool)
    {
        var detail = tool.Characters is { } size ? UiText.Format("ToolResultSize", size) : UiText.Get("ToolResultUnavailable");
        var status = tool.Failed ? " · " + UiText.Get("StatusError") : string.Empty;
        var label = DetailLabel($"{tool.Tool} · {detail}{status}");
        label.Classes.Add(tool.Failed ? "danger" : "muted");
        return label;
    }

    private void RenderUsageStatus(ChatUsage? usage)
    {
        UsageStatusBar.IsVisible = usage is not null;
        if (usage is null)
        {
            UsageLimits.IsVisible = false;
            UsageStatusIcon.IsVisible = true;
            return;
        }

        if (usage.Context is { WindowTokens: > 0 } context)
        {
            var remaining = Math.Clamp(context.WindowTokens - context.UsedTokens, 0, context.WindowTokens);
            var percentage = 100d * remaining / context.WindowTokens;
            var status = UiText.Get("ContextRemaining");
            var used = UiText.Get("ContextUsed");
            ContextStatusLabel.Text = string.Format(CultureInfo.CurrentCulture, status, percentage, remaining, context.WindowTokens);
            ToolTip.SetTip(ContextStatusLabel, string.Format(CultureInfo.CurrentCulture, used, context.UsedTokens, context.WindowTokens));
        }
        else
        {
            ContextStatusLabel.Text = UiText.Get("ContextUnavailable");
            ToolTip.SetTip(ContextStatusLabel, null);
        }

        if (!ReferenceEquals(usage.Limits, _limitsSeen))
        {
            _limitsSeen = usage.Limits;
            _limitsUpdatedAt = usage.Limits is null ? null : DateTimeOffset.Now;
            RememberReportedLimits(usage.Limits);
        }

        var limits = usage.Limits is { Unavailable: false } available ? available : null;
        var session = limits?.Session;
        var weekly = limits?.Weekly;
        UsageLimits.IsVisible = session is not null || weekly is not null;
        UsageStatusIcon.IsVisible = !UsageLimits.IsVisible;
        var now = DateTimeOffset.Now;
        UsageLimits.SessionFraction = LimitRemaining(session, now) / 100d;
        UsageLimits.WeeklyFraction = LimitRemaining(weekly, now) / 100d;
        var description = UiText.Get("DetailsUsage");
        if (session is not null)
        {
            description += "\n" + LimitDescription("SessionLimit", session, now);
        }
        if (weekly is not null)
        {
            description += "\n" + LimitDescription("WeeklyLimit", weekly, now);
        }

        LineIcon.Label(UsageStatusButton, description);
    }

    private void OpenLimits(Flyout flyout)
    {
        var chat = Chat;
        var usage = chat?.Transcript.Usage;
        var updated = usage?.Limits is not null && ReferenceEquals(usage.Limits, _limitsSeen) ? _limitsUpdatedAt : null;
        Action openUsage = () =>
        {
            flyout.Hide();
            ShowDetails(ChatDetailsSection.Usage);
        };
        flyout.Content = LimitsPopupView.Create(usage?.Limits, (updated, chat is not null), openUsage);
        if (chat is not null && chat.Session.Profile.Kind is BackendKind.Claude or BackendKind.Codex)
        {
            _ = RefreshLimitsQuietlyAsync(chat, flyout);
        }
    }

    private async Task RefreshLimitsQuietlyAsync(ProjectChat chat, Flyout flyout)
    {
        try
        {
            await RefreshPlanLimitsAsync(chat, _lifetime.Token);
            if (flyout.IsOpen && ReferenceEquals(chat, Chat))
            {
                Action openUsage = () =>
                {
                    flyout.Hide();
                    ShowDetails(ChatDetailsSection.Usage);
                };
                flyout.Content = LimitsPopupView.Create(chat.Transcript.Usage.Limits, (_limitsUpdatedAt, false), openUsage);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Trace.TraceWarning($"Parley Desktop limits refresh failed: {error.Message}");
        }
    }

    private void RememberReportedLimits(PlanLimitsReported? limits)
    {
        if (limits is null || Chat is not { IsRunning: true } chat)
        {
            return;
        }

        var profile = chat.Session.Profile;
        if (!ReferenceEquals(_planLimits.Find(profile), limits))
        {
            _planLimits.Remember(profile, limits, DateTimeOffset.UtcNow);
        }
    }

    private async Task RefreshPlanLimitsAsync(ProjectChat chat, CancellationToken token)
    {
        var profile = chat.Session.NextProfile ?? chat.Session.Profile;
        var limits = await _backend.ReadLimitsAsync(profile, chat.WorkingDirectory, token);
        _planLimits.Remember(profile, limits, DateTimeOffset.UtcNow);
        var current = chat.Session.NextProfile ?? chat.Session.Profile;
        if (!current.SameAccount(profile))
        {
            return;
        }

        chat.Transcript.Usage.Limits = limits;
        if (Chat == chat)
        {
            RenderUsageStatus(chat.Transcript.Usage);
            RenderStatusBar(Project, chat);
            RenderChatDetails(chat, force: true);
        }
    }

    private void AddLimit(string name, PlanLimitWindow? limit, DateTimeOffset now)
    {
        if (limit is null)
        {
            return;
        }

        var remaining = LimitRemaining(limit, now);
        var percent = Math.Round(remaining);
        var detail = UiText.Format("LimitLeft", percent);
        if (limit.ResetsAt is { } reset && reset > now)
        {
            var interval = DurationText.Until(reset - now);
            detail = UiText.Format("UsageLimitReset", detail, interval);
        }
        var brush = name == "SessionLimit" ? "ParleyRingSessionBrush" : "ParleyRingWeeklyBrush";
        var label = UiText.Get(name);
        var meter = DetailParts.Meter(label, (100 - remaining, detail), brush);
        var description = LimitDescription(name, limit, now);
        ToolTip.SetTip(meter, description);
        ChatDetailsContent.Children.Add(meter);
    }

    private static string LimitDescription(string name, PlanLimitWindow limit, DateTimeOffset now)
    {
        var label = UiText.Get(name);
        var remaining = LimitRemaining(limit, now);
        var value = string.Format(CultureInfo.CurrentCulture, UiText.Get("LimitRemaining"), label, remaining);
        if (limit.ResetsAt is not { } reset || reset <= now)
        {
            return value;
        }

        var interval = reset - now;
        var duration = interval.TotalHours >= 1
            ? string.Format(CultureInfo.CurrentCulture, UiText.Get("LimitResetHours"), (int)interval.TotalHours, interval.Minutes)
            : UiText.Format("LimitResetMinutes", Math.Max(1, (int)Math.Ceiling(interval.TotalMinutes)));
        return string.Format(CultureInfo.CurrentCulture, UiText.Get("LimitWithReset"), value, duration, reset.ToLocalTime());
    }

    private static double LimitRemaining(PlanLimitWindow? limit, DateTimeOffset now) =>
        limit?.RemainingPercent(now) ?? 0d;

    private async Task ExportUsageAsync(ChatUsage usage)
    {
        var options = new FilePickerSaveOptions { Title = UiText.Get("ExportUsage"), SuggestedFileName = "parley-usage.xml" };
        if (await StorageProvider.SaveFilePickerAsync(options) is not { } file)
        {
            return;
        }

        await using var output = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(output);
        await writer.WriteAsync(usage.Export());
        if (output.CanSeek)
        {
            await writer.FlushAsync();
            output.SetLength(output.Position);
        }
    }

    private void RenderAgents(ProjectChat chat)
    {
        var controls = ChatDetailsContent.Children;
        AddDetailAction(IconGeometry.External, UiText.Get("OpenAgentsWindow"), () => OpenAgentWindow(chat));
        AddDetailAction(IconGeometry.ArrowUpRight, UiText.Get("SendContext"), () => RunAsync(() => ShowContextHandoffAsync(chat)));
        var nodes = GraphNodes(chat);
        var context = TranscriptContextFor(chat);
        if (!nodes.Any(node => node.Id == _selectedAgent))
        {
            _selectedAgent = AgentGraphBuilder.MainId;
        }

        var canvas = new AgentGraphCanvas { Height = 220 };
        var details = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        canvas.Show(nodes, _selectedAgent);
        details.Content = AgentDetailsView.Create(nodes.First(node => node.Id == _selectedAgent), context);
        canvas.NodeSelected += id =>
        {
            _selectedAgent = id;
            canvas.Show(nodes, id);
            details.Content = AgentDetailsView.Create(nodes.First(node => node.Id == id), context);
        };
        controls.Add(canvas);
        controls.Add(details);
        controls.Add(SectionHeader(UiText.Get("RelatedChats"), RoleStartMenu(chat)));
        RenderDelegations(chat);
        var delegated = ReadDelegations(chat);
        var sessions = Project?.Sessions ?? [];
        var related = 0;
        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (session.ParentChat != chat.Session.Id && session.Id != chat.Session.ParentChat ||
                delegated?.Rows.Any(row => row.ChildId == session.Id) == true)
            {
                continue;
            }

            related++;
            var parent = session.Id == chat.Session.ParentChat;
            var status = _chats.Find(session.Id)?.Status ?? ProjectStatus.Idle;
            var icon = new LineIcon { Data = parent ? IconGeometry.Back : IconGeometry.Chat, Width = 15, Height = 15 };
            icon.Classes.Add("muted");
            var text = new StackPanel
            {
                Spacing = 2,
                Children = { DetailLabel(CommandPaletteIndex.SessionLabel(session), "strong"),
                    DetailLabel($"{UiText.Get(parent ? "ParentChat" : "ChildChat")} · {UiText.Get("Status" + status)}", "caption") }
            };
            var open = LineIcon.CompactButton(IconGeometry.ChevronRight, UiText.Get("OpenDelegatedChat"));
            var id = session.Id;
            open.Click += (_, _) => RunAsync(() => SelectSessionAsync(chat.Root, id));
            controls.Add(DetailRow(icon, text, open));
        }

        if (related == 0 && delegated is null)
        {
            controls.Add(DetailLabel(UiText.Get("NoRelatedChats"), "caption"));
        }

        var graph = DetailButton("AgentGraph", ShowAgentGraph);
        graph.Classes.Add("small");
        graph.Classes.Add("quiet");
        controls.Add(graph);
    }

    private Button RoleStartMenu(ProjectChat chat)
    {
        var button = LineIcon.CompactButton(IconGeometry.Add, UiText.Get("StartRoleChat"));
        var menu = new MenuFlyout();
        (string Resource, Avalonia.Media.Geometry Icon)[] roles =
            [("StartOrchestrator", IconGeometry.Workflow), ("StartWorker", IconGeometry.Wrench), ("StartReviewer", IconGeometry.Eye)];
        for (var index = 0; index < roles.Length; index++)
        {
            var role = roles[index].Resource;
            var item = new MenuItem { Header = UiText.Get(role), Icon = MenuIcon(roles[index].Icon) };
            item.Click += (_, _) => RunAsync(() => CreateRelatedChatAsync(chat, role));
            menu.Items.Add(item);
        }

        button.Flyout = menu;
        return button;
    }

    private void OpenAgentWindow(ProjectChat chat)
    {
        var context = TranscriptContextFor(chat);
        var window = new AgentGraphWindow(() => GraphNodes(chat), context, _workspace.Preferences.AgentGraphDetailsWidth);
        window.DetailsWidthChanged += SaveAgentGraphDetailsWidth;
        window.AddActions += AddGraphActions;
        window.OpenChat += id => RunAsync(async () =>
        {
            await SelectSessionAsync(chat.Root, id);
            await _selectionLoad;
            if (Project?.SelectedSession == id)
            {
                ShowWorkspaceScreen();
                Activate();
            }
        });
        chat.Changed += window.OnChatChanged;
        window.Closed += (_, _) => chat.Changed -= window.OnChatChanged;
        window.Show(this);
    }

    private async Task CreateRelatedChatAsync(ProjectChat source, string? role)
    {
        if (Project is not { } project || !await FilePane.CloseForWorkspaceChangeAsync(this))
        {
            return;
        }

        var duplicate = role == "DuplicateChat";
        var name = role switch
        {
            "StartOrchestrator" => "orchestrator",
            "StartWorker" => "worker",
            "StartReviewer" => "reviewer",
            _ => null
        };
        var preset = duplicate ? source.Role : name is null ? null : _roleCatalog.Roles.GetValueOrDefault(name);
        var profile = duplicate ? source.Session.Profile : preset is null ? ComposerProfile : ResolveRoleProfile(preset, ComposerProfile, project);
        if (profile is null)
        {
            return;
        }

        var persistence = new ChatPersistence(project.Root, _locks, _worktrees);
        var isolation = (source.Configuration.Skills, UseWorktree: false, ScopedLease: true);
        var saved = await persistence.CreateAsync(profile, _lifetime.Token, isolation);
        var title = duplicate ? UiText.Get("DuplicateChat") : preset is null ? null : RoleLabel(preset);
        saved = saved with
        {
            ParentChat = source.Session.Id, PendingContext = source.Transcript.Context(), Options = source.Session.Options,
            Title = title,
            Role = preset?.Name, RolePreset = duplicate ? source.Session.RolePreset : preset
        };
        if (duplicate)
        {
            saved = await persistence.CopyHistoryAsync(source.Session, saved, _lifetime.Token);
            var fork = source.Transcript.BackendSessionId;
            saved = saved with { ForkBackendSessionId = fork, PendingContext = null, Role = source.Session.Role,
                PendingAutoSkills = source.Session.PendingAutoSkills };
        }
        await UpdateProjectAsync(project.Root, current => current with
        {
            Sessions = [.. current.Sessions, saved], SelectedSession = saved.Id
        });
        RestoreSelectedChat(source.Configuration);
        ProjectPane.SelectedItem = ChatTab;
    }

    private async Task UpdateOptionsAsync(ProjectChat chat, ChatOptions options, IReadOnlyList<QueuedAutoSkill>? pending = null)
    {
        await ChangeChatOptionsAsync(chat, session => session with { Options = options, PendingAutoSkills = pending ?? session.PendingAutoSkills });
    }

    private async Task ChangeChatOptionsAsync(ProjectChat chat, Func<SavedSession, SavedSession> change)
    {
        var id = chat.Session.Id;
        await chat.EnsureWritableAsync(_lifetime.Token);
        await UpdateProjectAsync(chat.Root, project => project with
        {
            Sessions = project.Sessions.Select(session => session.Id == id ? change(session with
            {
                PendingAutoSkills = session.PendingAutoSkills ?? chat.Session.PendingAutoSkills
            }) : session).ToArray()
        });
        if (_workspace.Find(chat.Root)?.Sessions.FirstOrDefault(session => session.Id == id) is { } saved)
        {
            chat.SetOptions(saved.Options, saved.PendingAutoSkills);
        }
    }

    private void RenderClaudeSkills(ProjectChat chat, ChatOptions options, IReadOnlyList<Parley.Desktop.Configuration.ClaudeProjectSkill> skills)
    {
        var controls = ChatDetailsContent.Children;
        var editable = chat.IsWritable && !chat.HasStarted;
        var names = skills.Select(skill => skill.Name).ToArray();
        var all = editable
            ? AllSwitch(chat, names, (options.DisabledClaudeSkills, disabled => chat.Session.Options with { DisabledClaudeSkills = disabled }))
            : null;
        controls.Add(SectionHeader(UiText.Get("ProjectClaudeSkills"), all));
        var shown = 0;
        for (var index = 0; index < skills.Count; index++)
        {
            var skill = skills[index];
            if (!MatchesDetailsFilter(skill.Name) && !MatchesDetailsFilter(skill.Description))
            {
                continue;
            }

            shown++;
            var enabled = !options.DisabledClaudeSkills.Contains(skill.Name, StringComparer.Ordinal);
            var toggle = DetailSwitch(enabled, editable);
            toggle.IsCheckedChanged += (_, _) => RunAsync(() =>
            {
                var updated = ToggleName(chat.Session.Options.DisabledClaudeSkills, skill.Name, toggle.IsChecked != true);
                return UpdateOptionsAsync(chat, chat.Session.Options with { DisabledClaudeSkills = updated });
            });
            var title = new TextBlock { Text = "/" + skill.Name, FontWeight = Avalonia.Media.FontWeight.Medium };
            var text = new StackPanel { Spacing = 2, Children = { title } };
            if (!string.IsNullOrWhiteSpace(skill.Description))
            {
                var description = DetailLabel(skill.Description, "small muted");
                description.MaxLines = 3;
                description.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(description, skill.Description);
                text.Children.Add(description);
            }

            if (!enabled)
            {
                text.Children.Add(DetailLabel(UiText.Get("SkillOffInChat"), "caption"));
            }

            controls.Add(DetailRow(toggle, text));
        }

        if (shown == 0)
        {
            controls.Add(DetailLabel(UiText.Get("NoMatches"), "muted"));
        }

        controls.Add(DetailLabel(UiText.Get(editable ? "ProjectClaudeSkillsHint" : "ProjectClaudeSkillsFixed"), "caption"));
    }

    private static BackendProfile ChatProfile(ProjectChat chat) => chat.Session.NextProfile ?? chat.Session.Profile;

    private bool MatchesDetailsFilter(string item)
    {
        var query = ChatDetailsSearch.Text;
        return string.IsNullOrWhiteSpace(query) || item.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private static IReadOnlyList<string> ToggleName(IReadOnlyList<string> values, string name, bool add) =>
        add ? values.Append(name).Distinct(StringComparer.Ordinal).ToArray() : values.Where(item => item != name).ToArray();

    private static TextBlock DetailLabel(string text) => DetailParts.Label(text);

    private static TextBlock DetailLabel(string? text, string classes) => DetailParts.Label(text, classes);

    private static Control EmptyDetail(Avalonia.Media.Geometry icon, string text) => DetailParts.Empty(icon, text);

    private static Control DetailCallout(string text, string tone) => DetailParts.Callout(text, tone);

    private static Control SectionHeader(string title, Control? trailing = null) => DetailParts.Section(title, trailing);

    private static ToggleSwitch DetailSwitch(bool on, bool enabled) => DetailParts.Switch(on, enabled);

    private static Control DetailRow(Control leading, Control content, Control? trailing = null) => DetailParts.Row(leading, content, trailing);

    private void AddDetailAction(Avalonia.Media.Geometry icon, string label, Action action, bool enabled = true)
    {
        var button = LineIcon.CompactButton(icon, label);
        button.IsEnabled = enabled && !_busyVisible;
        button.Click += (_, _) => action();
        DetailsActions.Children.Add(button);
    }

    private static Button DetailButton(string resource, Action action)
    {
        var button = new Button { Content = UiText.Get(resource) };
        button.Click += (_, _) => action();
        return button;
    }
}
