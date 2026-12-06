using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using System.Globalization;
using Parley.Core;
using Parley.Core.Mcp;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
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
        ChatDetailsSection.Mcp, ChatDetailsSection.Skills, ChatDetailsSection.Usage, ChatDetailsSection.Presets
    ];

    private (Guid Id, ChatDetailsSection Section, string State)? _renderedDetails;
    private Task _delegationWork = Task.CompletedTask;
    private bool _usageTurnsExpanded;
    private bool _largeResultsExpanded;

    private void BindChatDetails()
    {
        LineIcon.Label(ChatDetailsButton, UiText.Get("ChatDetails"));
        LineIcon.Label(CloseDetailsButton, UiText.Get("CloseDetails"));
        DetailsSectionPicker.ItemsSource = DetailsSections.Select(section => UiText.Get("Details" + section)).ToArray();
        DetailsSectionPicker.SelectedIndex = 0;
        ChatDetailsSearch.PlaceholderText = UiText.Get("FilterItems");
        ChatDetailsButton.Click += (_, _) =>
        {
            ProjectPane.SelectedItem = ChatTab;
            SetChatDetailsOpen(!ChatDetailsLayout.IsPaneOpen);
        };
        CloseDetailsButton.Click += (_, _) => SetChatDetailsOpen(false);
        UsageStatusButton.Click += (_, _) =>
        {
            DetailsSectionPicker.SelectedIndex = Array.IndexOf(DetailsSections, ChatDetailsSection.Usage);
            SetChatDetailsOpen(true);
        };
        DetailsSectionPicker.SelectionChanged += (_, _) => RenderChatDetails(Chat, force: true);
        ChatDetailsSearch.TextChanged += (_, _) => RenderChatDetails(Chat, force: true);
        SizeChanged += (_, args) =>
        {
            ChatDetailsLayout.DisplayMode = args.NewSize.Width < 1000 ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
            InteractionScroll.MaxHeight = Math.Clamp(args.NewSize.Height * 0.36, 160, 380);
        };
    }

    private void SetChatDetailsOpen(bool open)
    {
        ChatDetailsLayout.IsPaneOpen = open;
        ChatDetailsButton.Classes.Set("selected", open);
        RenderChatDetails(Chat, force: true);
    }

    private void RenderChatDetails(ProjectChat? chat, bool force = false)
    {
        if (!ChatDetailsLayout.IsPaneOpen || DetailsSectionPicker.SelectedIndex < 0)
        {
            return;
        }

        var section = DetailsSections[DetailsSectionPicker.SelectedIndex];
        ChatDetailsSearch.IsVisible = section is ChatDetailsSection.Mcp or ChatDetailsSection.Skills;
        if (chat is null)
        {
            ChatDetailsContent.Children.Clear();
            ChatDetailsContent.Children.Add(DetailLabel(UiText.Get("EmptyDetails")));
            _renderedDetails = null;
            return;
        }

        var transcript = chat.Transcript;
        var options = chat.Session.Options;
        var state = section switch
        {
            ChatDetailsSection.Todos => transcript.TodoRevision.ToString(CultureInfo.InvariantCulture),
            ChatDetailsSection.Plan => $"{ComposerMode}:{chat.CanSend}:{transcript.LatestPlan}",
            ChatDetailsSection.Tasks => $"{chat.Status}:{chat.QueuedCount}:{transcript.Progress}",
            ChatDetailsSection.Agents => string.Join(',', Project?.Sessions.Select(session => $"{session.Id}:{_chats.Find(session.Id)?.Status}") ?? []),
            ChatDetailsSection.Mcp => chat.Configuration.McpSnapshot?.Revision + "|" + chat.Configuration.McpError +
                "|" + string.Join(',', chat.McpStatuses.Values.Select(status => status.ToString())) + "|" + string.Join(',', options.DisabledServers),
            ChatDetailsSection.Skills => string.Join(',', chat.Configuration.Skills.Skills) +
                "|" + string.Join(',', options.DisabledSkills) + "|" + string.Join(',', options.AutoSkills) +
                "|" + string.Join(',', chat.Session.PendingAutoSkills?.Select(skill => skill.Id) ?? []),
            ChatDetailsSection.Usage => $"{transcript.Usage.Input}:{transcript.Usage.Output}:{transcript.Usage.Context}:{transcript.Usage.Limits}:{transcript.Usage.Reasoning}:{transcript.Usage.CacheRead}:{transcript.Usage.CacheWrite}:{transcript.Usage.ToolRevision}",
            _ => string.Join(',', _workspace.ChatPresets.Keys) + "|" + PresetMatching(options) + "|" + _workspace.DefaultPreset
        };
        var signature = (chat.Session.Id, section, state ?? string.Empty);
        if (!force && _renderedDetails == signature)
        {
            return;
        }

        _renderedDetails = signature;
        var controls = ChatDetailsContent.Children;
        controls.Clear();
        switch (section)
        {
            case ChatDetailsSection.Todos:
                RenderTodos(transcript.Todos);
                break;
            case ChatDetailsSection.Plan:
                RenderPlan(chat);
                break;
            case ChatDetailsSection.Tasks:
                if (chat.IsRunning)
                {
                    var progress = transcript.Progress;
                    var stage = string.IsNullOrWhiteSpace(progress?.Stage) ? UiText.Get("CurrentRun") : progress.Stage;
                    controls.Add(DetailLabel(stage));
                    if (progress?.Fraction is { } fraction && double.IsFinite(fraction))
                    {
                        controls.Add(new ProgressBar { Value = Math.Clamp(fraction, 0d, 1d) * 100 });
                    }

                    controls.Add(DetailButton("StopTask", () => chat.Cancel(false)));
                }

                if (chat.QueuedCount > 0)
                {
                    controls.Add(DetailLabel(UiText.Format("QueuedCount", chat.QueuedCount)));
                    controls.Add(DetailButton("ClearQueue", chat.ClearQueue));
                }
                break;
            case ChatDetailsSection.Agents:
                RenderAgents(chat);
                break;
            case ChatDetailsSection.Mcp:
                RenderMcp(chat, options);
                break;
            case ChatDetailsSection.Skills:
                RenderSkills(chat, options);
                break;
            case ChatDetailsSection.Usage:
                RenderUsage(transcript.Usage);
                break;
            case ChatDetailsSection.Presets:
                RenderPresets(chat, options);
                break;
        }

        if (controls.Count == 0)
        {
            controls.Add(DetailLabel(UiText.Get("NoItems")));
        }
    }

    private void RenderTodos(IReadOnlyList<ChatTodo> todos)
    {
        var controls = ChatDetailsContent.Children;
        if (todos.Count == 0)
        {
            controls.Add(DetailLabel(UiText.Get("NoTodos")));
            return;
        }

        for (var index = 0; index < todos.Count; index++)
        {
            var todo = todos[index];
            var active = todo.Status == ChatTodoStatus.InProgress;
            var completed = todo.Status == ChatTodoStatus.Completed;
            var text = active && !string.IsNullOrWhiteSpace(todo.ActiveText) ? todo.ActiveText : todo.Text;
            var label = DetailLabel(text);
            label.Classes.Set("muted", completed);
            var icon = new LineIcon { Data = completed ? IconGeometry.Check : active ? IconGeometry.Clock : IconGeometry.Circle };
            icon.Classes.Add("todo-status");
            icon.Classes.Set("active", active);
            icon.Classes.Set("completed", completed);
            icon.VerticalAlignment = VerticalAlignment.Top;
            var status = UiText.Get("Todo" + todo.Status);
            AutomationProperties.SetName(label, text + " · " + status);
            ToolTip.SetTip(label, status);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
            Grid.SetColumn(label, 1);
            row.Children.Add(icon);
            row.Children.Add(label);
            controls.Add(row);
        }
    }

    private void RenderPlan(ProjectChat chat)
    {
        var controls = ChatDetailsContent.Children;
        var plan = chat.Transcript.LatestPlan;
        if (!string.IsNullOrWhiteSpace(plan))
        {
            controls.Add(ChatMarkdown.Render(plan));
            return;
        }

        controls.Add(DetailLabel(UiText.Get("NoPlan")));
        if (chat.CanSend && ComposerMode != PermissionMode.Plan &&
            ComposerModes(ComposerProfile.Kind, chat.WorktreeAvailable).Contains(PermissionMode.Plan))
        {
            var planMode = DetailButton("SwitchToPlan", () => ChangeMode(PermissionMode.Plan));
            controls.Add(planMode);
        }
    }

    private void RenderMcp(ProjectChat chat, ChatOptions options)
    {
        var names = chat.Configuration.Servers;
        if (names.Count == 0)
        {
            var key = chat.Configuration.McpError is null ? "NoMcpServers" : "McpConfigurationInvalid";
            ChatDetailsContent.Children.Add(DetailLabel(UiText.Get(key)));
        }

        AddConfigurationSwitch(chat, names, (options.DisabledServers, servers => chat.Session.Options with { DisabledServers = servers }));
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];
            if (!MatchesDetailsFilter(name))
            {
                continue;
            }

            var state = chat.McpStatuses.GetValueOrDefault(name)?.State ?? McpServerState.None;
            var label = name + " · " + UiText.Get("McpStatus" + state);
            var enabled = !options.DisabledServers.Contains(name, StringComparer.Ordinal);
            var toggle = new CheckBox { Content = label, IsChecked = enabled, IsEnabled = chat.IsWritable };
            toggle.Click += (_, _) => RunAsync(() =>
            {
                var updated = ToggleName(chat.Session.Options.DisabledServers, name, toggle.IsChecked != true);
                return UpdateOptionsAsync(chat, chat.Session.Options with { DisabledServers = updated });
            });
            ChatDetailsContent.Children.Add(toggle);
        }

        ChatDetailsContent.Children.Add(DetailButton("ManageConfiguration", () => OpenSettings(SettingsCategory.McpAndSkills)));
    }

    private void RenderSkills(ProjectChat chat, ChatOptions options)
    {
        var skills = chat.Configuration.Skills.Skills;
        var names = skills.Select(skill => skill.Name).ToArray();
        AddConfigurationSwitch(chat, names, (options.DisabledSkills, disabled => chat.Session.Options with { DisabledSkills = disabled }));
        for (var index = 0; index < skills.Count; index++)
        {
            var skill = skills[index];
            if (!MatchesDetailsFilter(skill.Name))
            {
                continue;
            }

            var enabled = !options.DisabledSkills.Contains(skill.Name, StringComparer.Ordinal);
            var toggle = new CheckBox { Content = skill.Name, IsChecked = enabled, IsEnabled = chat.IsWritable };
            ToolTip.SetTip(toggle, skill.Description);
            toggle.Click += (_, _) => RunAsync(() =>
            {
                var updated = ToggleName(chat.Session.Options.DisabledSkills, skill.Name, toggle.IsChecked != true);
                return UpdateOptionsAsync(chat, chat.Session.Options with { DisabledSkills = updated });
            });
            ChatDetailsContent.Children.Add(toggle);
        }

        var heading = DetailLabel(UiText.Get("ChatAutoSkills"));
        heading.Classes.Add("heading");
        ChatDetailsContent.Children.Add(heading);
        for (var index = 0; index < options.AutoSkills.Count; index++)
        {
            var invocation = options.AutoSkills[index];
            var name = AutoSkillQueue.SkillName(invocation);
            if (MatchesDetailsFilter(name))
            {
                ChatDetailsContent.Children.Add(AutoSkillRow(chat, invocation));
            }
        }

        if (skills.Count > 0 && chat.IsWritable)
        {
            var picker = new ComboBox { ItemsSource = names, PlaceholderText = UiText.Get("ChooseAutoSkill") };
            picker.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            var arguments = AutoSkillArguments();
            var add = DetailButton("AutoSkill", () =>
            {
                if (picker.SelectedItem is string name)
                {
                    var invocation = AutoSkillInvocation(name, arguments.Text);
                    RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Enqueue(session, invocation)));
                }
            });
            add.IsEnabled = false;
            picker.SelectionChanged += (_, _) => add.IsEnabled = picker.SelectedItem is string;
            ChatDetailsContent.Children.Add(picker);
            ChatDetailsContent.Children.Add(arguments);
            ChatDetailsContent.Children.Add(add);
        }

        ChatDetailsContent.Children.Add(DetailButton("ManageConfiguration", () => OpenSettings(SettingsCategory.McpAndSkills)));
    }

    private Control AutoSkillRow(ProjectChat chat, string invocation)
    {
        var name = AutoSkillQueue.SkillName(invocation);
        var label = DetailLabel("/" + name);
        var queued = chat.Session.PendingAutoSkills?.Any(skill => skill.Name == name) == true;
        var disabled = chat.Session.Options.DisabledSkills.Contains(name, StringComparer.Ordinal);
        var stateKey = disabled ? "AutoSkillDisabled" : queued ? "AutoSkillQueued" : "AutoSkillNotQueued";
        var state = DetailLabel(UiText.Get(stateKey));
        state.Classes.Add("muted");
        var arguments = AutoSkillArguments();
        arguments.Text = invocation[name.Length..].Trim();
        arguments.IsReadOnly = !chat.IsWritable;
        var save = AutoSkillAction(IconGeometry.Check, UiText.Get("EditAutoSkillArguments"), () =>
        {
            var updated = AutoSkillInvocation(name, arguments.Text);
            RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Edit(session, updated)));
        });
        save.IsEnabled = false;
        arguments.TextChanged += (_, _) =>
            save.IsEnabled = chat.IsWritable && AutoSkillInvocation(name, arguments.Text) != invocation;
        var queue = AutoSkillAction(queued ? IconGeometry.Skip : IconGeometry.Reload,
            UiText.Get(queued ? "SkipAutoSkill" : "ResumeAutoSkill"), () =>
                RunAsync(() => ChangeChatOptionsAsync(chat, session => queued
                    ? AutoSkillQueue.Skip(session, name) : AutoSkillQueue.Enqueue(session, invocation))));
        queue.IsEnabled = chat.IsWritable && (queued || !disabled);
        var remove = AutoSkillAction(IconGeometry.Close, UiText.Format("RemoveAutoSkill", name),
            () => RunAsync(() => ChangeChatOptionsAsync(chat, session => AutoSkillQueue.Remove(session, name))));
        remove.IsEnabled = chat.IsWritable;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { save, queue, remove } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
        Grid.SetColumn(actions, 1);
        row.Children.Add(arguments);
        row.Children.Add(actions);
        var content = new StackPanel { Spacing = 4, Children = { label, state, row } };
        var card = new Border { Child = content };
        card.Classes.Add("inset");
        return card;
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
        var icon = new LineIcon { Data = geometry };
        var button = new Button { Content = icon };
        button.Classes.Add("quiet");
        button.Classes.Add("icon");
        LineIcon.Label(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private void AddConfigurationSwitch(ProjectChat chat, IReadOnlyList<string> names,
        (IReadOnlyList<string> Disabled, Func<IReadOnlyList<string>, ChatOptions> Update) configuration)
    {
        if (names.Count == 0)
        {
            return;
        }

        var disabled = names.Count(name => configuration.Disabled.Contains(name, StringComparer.Ordinal));
        var allOn = disabled == 0;
        var toggle = new CheckBox { Content = UiText.Get("EnableAll"), IsThreeState = true, IsEnabled = chat.IsWritable };
        toggle.IsChecked = allOn ? true : disabled == names.Count ? false : null;
        toggle.Click += (_, _) => RunAsync(() =>
        {
            var updated = allOn ? configuration.Disabled.Union(names, StringComparer.Ordinal).ToArray()
                : configuration.Disabled.Except(names, StringComparer.Ordinal).ToArray();
            return UpdateOptionsAsync(chat, configuration.Update(updated));
        });
        ChatDetailsContent.Children.Add(toggle);
    }

    private void RenderUsage(ChatUsage usage)
    {
        var controls = ChatDetailsContent.Children;
        controls.Add(DetailLabel($"{UiText.Get("InputTokens")} · {usage.Input:N0}"));
        controls.Add(DetailLabel($"{UiText.Get("OutputTokens")} · {usage.Output:N0}"));
        controls.Add(DetailLabel($"{UiText.Get("CacheReadTokens")} · {usage.CacheRead:N0}"));
        controls.Add(DetailLabel($"{UiText.Get("CacheWriteTokens")} · {usage.CacheWrite:N0}"));
        controls.Add(DetailLabel($"{UiText.Get("ReasoningTokens")} · {usage.Reasoning:N0}"));
        if (usage.PeakContext > 0)
        {
            controls.Add(DetailLabel($"{UiText.Get("PeakContext")} · {usage.PeakContext:N0}"));
        }
        foreach (var item in usage.ByModel)
        {
            controls.Add(DetailLabel($"{item.Model} · {item.Tokens:N0}"));
        }

        var rows = new StackPanel { Spacing = 5 };
        foreach (var turn in usage.Turns.TakeLast(30).Reverse())
        {
            var detail = UiText.Get("UsageTurnDetail");
            var label = turn.MetricsReported
                ? string.Format(CultureInfo.CurrentCulture, detail, turn.Input, turn.Output, turn.CacheRead, turn.CacheWrite, turn.Reasoning)
                : UiText.Get("NoTokenUsageReported");
            var model = string.IsNullOrWhiteSpace(turn.Model) ? UiText.Get("DetailsUsage") : turn.Model;
            var heading = DetailLabel(model);
            heading.Classes.Add("caption");
            var breakdown = new StackPanel { Spacing = 3, Children = { heading, DetailLabel(label) } };
            foreach (var call in usage.ToolsFor(turn.Id))
            {
                breakdown.Children.Add(ToolUsageLabel(call));
            }

            var card = new Border { Child = breakdown };
            card.Classes.Add("inset");
            rows.Children.Add(card);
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
        var context = usage.Context is { } window ? $"{window.UsedTokens:N0} / {window.WindowTokens:N0}" : "—";
        controls.Add(DetailLabel($"{UiText.Get("ContextStatus")} · {context}"));
        if (usage.Limits is { Unavailable: false } limits)
        {
            AddLimit("SessionLimit", limits.Session);
            AddLimit("WeeklyLimit", limits.Weekly);
        }

        if (Chat is { } chat && chat.Session.Profile.Kind is BackendKind.Claude or BackendKind.Codex)
        {
            controls.Add(DetailButton("RefreshLimits", () => RunAsync(async () =>
            {
                await RefreshPlanLimitsAsync(chat, _lifetime.Token);
            })));
        }

        controls.Add(DetailButton("CopyUsage", () => RunAsync(async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(usage.Export());
            }
        })));
        controls.Add(DetailButton("ExportUsage", () => RunAsync(() => ExportUsageAsync(usage))));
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

    private async Task RefreshPlanLimitsAsync(ProjectChat chat, CancellationToken token)
    {
        var profile = chat.Session.Profile;
        var limits = await _backend.ReadLimitsAsync(profile, chat.WorkingDirectory, token);
        if (!chat.Session.Profile.SameAccount(profile))
        {
            return;
        }

        chat.Transcript.Usage.Limits = limits;
        if (Chat == chat)
        {
            RenderUsageStatus(chat.Transcript.Usage);
            RenderChatDetails(chat, force: true);
        }
    }

    private void AddLimit(string name, PlanLimitWindow? limit)
    {
        if (limit is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var value = LimitDescription(name, limit, now);
        var progress = new ProgressBar { Value = LimitRemaining(limit, now) };
        AutomationProperties.SetName(progress, value);
        var label = DetailLabel(value);
        ChatDetailsContent.Children.Add(label);
        ChatDetailsContent.Children.Add(progress);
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

    private static double LimitRemaining(PlanLimitWindow? limit, DateTimeOffset now)
    {
        if (limit is null)
        {
            return 0d;
        }

        return limit.ResetsAt <= now ? 100d : double.IsFinite(limit.UsedPercent)
            ? Math.Clamp(100d - limit.UsedPercent, 0d, 100d) : 0d;
    }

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

    private void RenderPresets(ProjectChat chat, ChatOptions options)
    {
        var controls = ChatDetailsContent.Children;
        var names = _workspace.ChatPresets.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        var picker = new ComboBox { ItemsSource = names, HorizontalAlignment = HorizontalAlignment.Stretch };
        var input = new TextBox { PlaceholderText = UiText.Get("PresetName") };
        var applied = PresetMatching(options);
        picker.SelectedItem = applied ?? _workspace.DefaultPreset ?? names.FirstOrDefault();
        picker.PlaceholderText = UiText.Get("DetailsPresets");
        var activeLabel = applied is null ? UiText.Get("PresetCustom") : UiText.Format("PresetActive", applied);
        var defaultLabel = _workspace.DefaultPreset is { } current
            ? UiText.Format("PresetDefaultActive", current) : UiText.Get("PresetNoDefault");
        controls.Add(DetailLabel(activeLabel));
        controls.Add(DetailLabel(defaultLabel));
        controls.Add(picker);
        controls.Add(input);
        var errorLabel = DetailLabel(string.Empty);
        errorLabel.Classes.Add("danger");
        errorLabel.IsVisible = false;
        controls.Add(errorLabel);

        void Report(string key)
        {
            errorLabel.Text = UiText.Get(key);
            errorLabel.IsVisible = true;
        }

        string? ReadName()
        {
            if (input.Text?.Trim() is not { Length: > 0 and <= 80 } name)
            {
                Report("PresetNameRequired");
                return null;
            }

            if (_workspace.ChatPresets.ContainsKey(name))
            {
                Report("PresetNameInUse");
                return null;
            }

            return name;
        }

        async Task SaveAsync(Func<WorkspaceState, WorkspaceState> change)
        {
            _workspace = await _store.UpdateAsync(change, _lifetime.Token);
            RenderChatDetails(chat, force: true);
        }

        var save = DetailButton("SavePreset", () => RunAsync(async () =>
        {
            if (ReadName() is { } name)
            {
                await SaveAsync(state =>
                {
                    var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
                    presets.Add(name, chat.Session.Options);
                    return state with { ChatPresets = presets };
                });
            }
        }));
        save.Classes.Add("primary");
        controls.Add(save);
        var apply = DetailButton("ApplyPreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name && _workspace.ChatPresets.TryGetValue(name, out var preset))
            {
                await UpdateOptionsAsync(chat, preset, AutoSkillQueue.FromOptions(preset));
            }
        }));
        var update = DetailButton("UpdatePreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name)
            {
                await SaveAsync(state =>
                {
                    var presets = new Dictionary<string, ChatOptions>(state.ChatPresets) { [name] = chat.Session.Options };
                    return state with { ChatPresets = presets };
                });
            }
        }));
        var rename = DetailButton("RenamePreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name && ReadName() is { } updated)
            {
                await SaveAsync(state =>
                {
                    var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
                    if (!presets.Remove(name, out var preset))
                    {
                        return state;
                    }

                    presets.Add(updated, preset);
                    return state with { ChatPresets = presets, DefaultPreset = state.DefaultPreset == name ? updated : state.DefaultPreset };
                });
            }
        }));
        var useByDefault = DetailButton("DefaultPreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name)
            {
                await SaveAsync(state => state with { DefaultPreset = state.DefaultPreset == name ? null : name });
            }
        }));
        var delete = DetailButton("DeletePreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name)
            {
                await SaveAsync(state =>
                {
                    var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
                    presets.Remove(name);
                    return state with { ChatPresets = presets, DefaultPreset = state.DefaultPreset == name ? null : state.DefaultPreset };
                });
            }
        }));
        delete.Classes.Add("danger");
        var actions = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Children = { apply, update, rename, useByDefault, delete } };
        controls.Add(actions);

        void UpdateActions()
        {
            var selected = picker.SelectedItem as string;
            var available = selected is not null;
            apply.IsEnabled = available && chat.IsWritable;
            update.IsEnabled = rename.IsEnabled = delete.IsEnabled = useByDefault.IsEnabled = available;
            useByDefault.Content = UiText.Get(available && selected == _workspace.DefaultPreset ? "ClearDefaultPreset" : "DefaultPreset");
        }

        picker.SelectionChanged += (_, _) => UpdateActions();
        UpdateActions();
    }

    private string? PresetMatching(ChatOptions options) =>
        _workspace.ChatPresets.FirstOrDefault(preset => options.Matches(preset.Value)).Key;

    private void RenderAgents(ProjectChat chat)
    {
        var controls = ChatDetailsContent.Children;
        var sessions = Project?.Sessions ?? [];
        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (session.ParentChat != chat.Session.Id && session.Id != chat.Session.ParentChat)
            {
                continue;
            }

            var label = session.Id == chat.Session.ParentChat ? "ParentChat" : "ChildChat";
            var status = _chats.Find(session.Id)?.Status ?? ProjectStatus.Idle;
            var text = $"{UiText.Get(label)} · {CommandPaletteIndex.SessionLabel(session)} · {UiText.Get("Status" + status)}";
            var button = new Button { Content = text };
            button.Click += (_, _) => RunAsync(() => SelectSessionAsync(chat.Root, session.Id));
            controls.Add(button);
        }

        controls.Add(DetailButton("SendContext", () => RunAsync(() => ShowContextHandoffAsync(chat))));
        controls.Add(DetailButton("AgentGraph", () => RunAsync(async () =>
        {
            var graph = new AgentGraphDialog(sessions, chat.Session.Id, _chats.Find);
            if (await graph.ShowDialog<Guid?>(this) is { } selected)
            {
                await SelectSessionAsync(chat.Root, selected);
            }
        })));
        controls.Add(DetailButton("StartOrchestrator", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartOrchestrator"))));
        controls.Add(DetailButton("StartWorker", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartWorker"))));
        controls.Add(DetailButton("StartReviewer", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartReviewer"))));
        if (chat.Session.ParentChat is { } parent && chat.Transcript.Context() is not null)
        {
            controls.Add(DetailButton("ReturnResult", () => RunAsync(() => ShowContextHandoffAsync(chat, parent: parent))));
        }

        if (chat.Role?.AllowedTargets.Count > 0 && sessions.Any(session =>
            session.ParentChat == chat.Session.Id && _chats.Find(session.Id)?.IsRunning == true))
        {
            controls.Add(DetailButton("StopChain", () =>
            {
                chat.ClearQueue();
                chat.Cancel(false);
                for (var index = 0; index < sessions.Count; index++)
                {
                    if (sessions[index].ParentChat == chat.Session.Id && _chats.Find(sessions[index].Id) is { } child)
                    {
                        child.ClearQueue();
                        child.Cancel(false);
                    }
                }
            }));
        }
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

        var persistence = new ChatPersistence(project.Root, _locks, _previewDirectory is null ? _worktrees : null);
        var isolation = (source.Configuration.Skills, !_workspace.Preferences.UseWorktrees, true);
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

    private void OnDelegationApproved(ProjectChat parent, IReadOnlyList<ChatDelegation> requests) =>
        _delegationWork = RunDelegationsAsync(_delegationWork, (parent, requests));

    private async Task RunDelegationsAsync(Task predecessor,
        (ProjectChat Parent, IReadOnlyList<ChatDelegation> Requests) work)
    {
        await predecessor;
        var token = _lifetime.Token;
        var parent = work.Parent;
        for (var index = 0; index < work.Requests.Count && !_closing && !token.IsCancellationRequested; index++)
        {
            var task = work.Requests[index];
            try
            {
                if (_workspace.Find(parent.Root) is not { } project ||
                    parent.Role?.AllowedTargets.Contains(task.Role, StringComparer.Ordinal) != true ||
                    !_roleCatalog.Roles.TryGetValue(task.Role, out var role))
                {
                    throw new InvalidOperationException("The handoff target is no longer available.");
                }

                var current = parent.Session.Profile;
                var profiles = _workspace.ProfilesFor(project);
                var profile = role.ResolveProfile(current, profiles).Profile
                    ?? throw new InvalidOperationException("The handoff target cannot resolve a provider and model.");
                var persistence = new ChatPersistence(parent.Root, _locks, _previewDirectory is null ? _worktrees : null);
                var isolation = (parent.Configuration.Skills, !_workspace.Preferences.UseWorktrees, true);
                var session = await persistence.CreateAsync(profile, token, isolation);
                session = session with
                {
                    ParentChat = parent.Session.Id, Title = SavedSession.TitleFromPrompt(task.Prompt), Role = role.Name,
                    RolePreset = role, PendingContext = parent.Transcript.Context(), DelegationDepth = parent.Session.DelegationDepth + 1
                };
                await UpdateProjectAsync(parent.Root, value => value with { Sessions = [.. value.Sessions, session] });
                if (_workspace.Find(parent.Root)?.Sessions.Any(item => item.Id == session.Id) != true)
                {
                    continue;
                }

                var request = (parent.Root, session, parent.Configuration);
                await OpenSelectedChatAsync(request, token);
                if (_chats.Find(session.Id) is { } child)
                {
                    child.Start(task.Prompt, token);
                }
                RenderWorkspace();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                parent.Transcript.Add("SpeakerError", UiText.Get("DelegationFailed"));
                OnChatChanged(parent);
            }
        }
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

    private bool MatchesDetailsFilter(string item)
    {
        var query = ChatDetailsSearch.Text;
        return string.IsNullOrWhiteSpace(query) || item.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private static IReadOnlyList<string> ToggleName(IReadOnlyList<string> values, string name, bool add) =>
        add ? values.Append(name).Distinct(StringComparer.Ordinal).ToArray() : values.Where(item => item != name).ToArray();

    private static TextBlock DetailLabel(string text) => new() { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    private static Button DetailButton(string resource, Action action)
    {
        var button = new Button { Content = UiText.Get(resource) };
        button.Click += (_, _) => action();
        return button;
    }
}
