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
            ChatDetailsSection.Todos => string.Join('\n', transcript.Todos),
            ChatDetailsSection.Plan => transcript.LatestPlan,
            ChatDetailsSection.Tasks => $"{chat.Status}:{chat.QueuedCount}",
            ChatDetailsSection.Agents => string.Join(',', Project?.Sessions.Select(session => $"{session.Id}:{_chats.Find(session.Id)?.Status}") ?? []),
            ChatDetailsSection.Mcp => string.Join(',', chat.McpStatuses.Values.Select(status => status.ToString())) + string.Join(',', options.DisabledServers),
            ChatDetailsSection.Skills => string.Join(',', options.DisabledSkills) + "|" + string.Join(',', options.AutoSkills),
            ChatDetailsSection.Usage => $"{transcript.Usage.Input}:{transcript.Usage.Output}:{transcript.Usage.Context}:{transcript.Usage.Limits}",
            _ => string.Join(',', _workspace.ChatPresets.Keys) + "|" + _workspace.DefaultPreset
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
                for (var index = 0; index < transcript.Todos.Count; index++)
                {
                    controls.Add(DetailLabel(transcript.Todos[index]));
                }
                break;
            case ChatDetailsSection.Plan when transcript.LatestPlan is { } plan:
                controls.Add(ChatMarkdown.Render(plan));
                break;
            case ChatDetailsSection.Tasks:
                if (chat.IsRunning)
                {
                    controls.Add(DetailLabel(UiText.Get("CurrentRun")));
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

    private void RenderMcp(ProjectChat chat, ChatOptions options)
    {
        var names = chat.Configuration.Servers;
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
    }

    private void RenderSkills(ProjectChat chat, ChatOptions options)
    {
        var skills = chat.Configuration.Skills.Skills;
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

        for (var index = 0; index < options.AutoSkills.Count; index++)
        {
            var name = options.AutoSkills[index];
            var remove = new Button { Content = name + " ×", IsEnabled = chat.IsWritable };
            remove.Click += (_, _) => RunAsync(() =>
            {
                var updated = ToggleName(chat.Session.Options.AutoSkills, name, false);
                return UpdateOptionsAsync(chat, chat.Session.Options with { AutoSkills = updated });
            });
            ChatDetailsContent.Children.Add(remove);
        }

        if (skills.Count > 0 && chat.IsWritable)
        {
            var arguments = new TextBox { PlaceholderText = UiText.Get("AutoSkillArguments") };
            ChatDetailsContent.Children.Add(arguments);
            var add = DetailButton("AutoSkill", () => RunAsync(async () =>
            {
                var invocation = arguments.Text?.Trim();
                if (!string.IsNullOrEmpty(invocation) && skills.Any(skill => skill.Name == invocation.Split(' ', 2)[0]))
                {
                    var values = ToggleName(chat.Session.Options.AutoSkills, invocation, true);
                    await UpdateOptionsAsync(chat, chat.Session.Options with { AutoSkills = values });
                }
            }));
            ChatDetailsContent.Children.Add(add);
        }
    }

    private void RenderUsage(ChatUsage usage)
    {
        var controls = ChatDetailsContent.Children;
        controls.Add(DetailLabel($"{UiText.Get("InputTokens")} · {usage.Input:N0}"));
        controls.Add(DetailLabel($"{UiText.Get("OutputTokens")} · {usage.Output:N0}"));
        foreach (var item in usage.ByModel)
        {
            controls.Add(DetailLabel($"{item.Model} · {item.Tokens:N0}"));
        }
        var context = usage.Context is { } window ? $"{window.UsedTokens:N0} / {window.WindowTokens:N0}" : "—";
        controls.Add(DetailLabel($"{UiText.Get("ContextStatus")} · {context}"));
        if (usage.Limits is { Unavailable: false } limits)
        {
            AddLimit("SessionLimit", limits.Session);
            AddLimit("WeeklyLimit", limits.Weekly);
        }

        if (Chat is { } chat && ComposerProfile.Kind is BackendKind.Claude or BackendKind.Codex)
        {
            controls.Add(DetailButton("RefreshLimits", () => RunAsync(async () =>
            {
                var fetched = await _backend.ReadLimitsAsync(ComposerProfile, chat.WorkingDirectory, _lifetime.Token);
                usage.Limits = fetched;
                RenderUsageStatus(usage);
                RenderChatDetails(chat, force: true);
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
            ContextStatusLabel.Text = null;
            ToolTip.SetTip(ContextStatusLabel, null);
        }

        var sessionLimit = usage.Limits is { Unavailable: false } limits ? limits.Session : null;
        UsageStatusButton.Content = sessionLimit is null ? UiText.Get("DetailsUsage") :
            UiText.Format("LimitRemaining", Math.Clamp(100 - sessionLimit.UsedPercent, 0, 100));
        AutomationProperties.SetName(UsageStatusButton, UiText.Get("DetailsUsage"));
    }

    private void AddLimit(string name, PlanLimitWindow? limit)
    {
        if (limit is null)
        {
            return;
        }

        var reset = limit.ResetsAt?.ToLocalTime().ToString("g");
        var progress = new ProgressBar { Value = Math.Clamp(100 - limit.UsedPercent, 0, 100) };
        var value = $"{UiText.Get(name)} · {progress.Value:N0}%";
        AutomationProperties.SetName(progress, value);
        var label = DetailLabel(reset is null ? value : value + " · " + reset);
        ChatDetailsContent.Children.Add(label);
        ChatDetailsContent.Children.Add(progress);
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
        picker.SelectedItem = _workspace.DefaultPreset;
        controls.Add(picker);
        controls.Add(input);
        controls.Add(DetailButton("SavePreset", () => RunAsync(async () =>
        {
            if (input.Text?.Trim() is not { Length: > 0 and <= 80 } name)
            {
                return;
            }

            _workspace = await _store.UpdateAsync(state =>
            {
                var presets = new Dictionary<string, ChatOptions>(state.ChatPresets) { [name] = options };
                return state with { ChatPresets = presets };
            }, _lifetime.Token);
            RenderChatDetails(chat, force: true);
        })));
        controls.Add(DetailButton("ApplyPreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name && _workspace.ChatPresets.TryGetValue(name, out var preset))
            {
                await UpdateOptionsAsync(chat, preset);
            }
        })));
        controls.Add(DetailButton("DefaultPreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name)
            {
                _workspace = await _store.UpdateAsync(state => state with { DefaultPreset = name }, _lifetime.Token);
                RenderChatDetails(chat, force: true);
            }
        })));
        controls.Add(DetailButton("DeletePreset", () => RunAsync(async () =>
        {
            if (picker.SelectedItem is string name)
            {
                _workspace = await _store.UpdateAsync(state =>
                {
                    var presets = new Dictionary<string, ChatOptions>(state.ChatPresets);
                    presets.Remove(name);
                    return state with { ChatPresets = presets, DefaultPreset = state.DefaultPreset == name ? null : state.DefaultPreset };
                }, _lifetime.Token);
                RenderChatDetails(chat, force: true);
            }
        })));
    }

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
        controls.Add(DetailButton("StartOrchestrator", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartOrchestrator"))));
        controls.Add(DetailButton("StartWorker", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartWorker"))));
        controls.Add(DetailButton("StartReviewer", () => RunAsync(() => CreateRelatedChatAsync(chat, "StartReviewer"))));
        if (chat.Session.ParentChat is { } parent && chat.Transcript.Context() is not null)
        {
            controls.Add(DetailButton("ReturnResult", () => RunAsync(() => ShowContextHandoffAsync(chat, parent: parent))));
        }

        if (chat.Session.Role == "orchestrator" && sessions.Any(session =>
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
        var profile = duplicate ? source.Session.Profile : ComposerProfile;
        var rolePrompt = role switch
        {
            "StartOrchestrator" => "Coordinate this task and delegate independent work or review as needed.\n\n",
            "StartWorker" => "Complete the assigned task using the project context and report the outcome.\n\n",
            "StartReviewer" => "Review the project changes described in the context. Report findings with file references.\n\n",
            _ => null
        };
        var persistence = new ChatPersistence(project.Root, _locks, _previewDirectory is null ? _worktrees : null);
        var isolation = (source.Configuration.Skills, !_workspace.Preferences.UseWorktrees, true);
        var saved = await persistence.CreateAsync(profile, _lifetime.Token, isolation);
        var roleName = role switch
        {
            "StartOrchestrator" => "orchestrator",
            "StartWorker" => "worker",
            "StartReviewer" => "reviewer",
            _ => null
        };
        saved = saved with
        {
            ParentChat = source.Session.Id, PendingContext = source.Transcript.Context(), Options = source.Session.Options,
            Title = role is null ? null : UiText.Get(role), Draft = rolePrompt, Role = roleName
        };
        if (duplicate)
        {
            saved = await persistence.CopyHistoryAsync(source.Session, saved, _lifetime.Token);
            var fork = source.Transcript.BackendSessionId;
            saved = saved with { ForkBackendSessionId = fork, PendingContext = null, Role = source.Session.Role };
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
                var persistence = new ChatPersistence(parent.Root, _locks, _previewDirectory is null ? _worktrees : null);
                var isolation = (parent.Configuration.Skills, !_workspace.Preferences.UseWorktrees, true);
                var profile = parent.Session.Profile;
                var session = await persistence.CreateAsync(profile, token, isolation);
                session = session with { ParentChat = parent.Session.Id, Title = SavedSession.TitleFromPrompt(task.Prompt), Role = task.Role };
                await UpdateProjectAsync(parent.Root, project => project with { Sessions = [.. project.Sessions, session] });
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

    private async Task UpdateOptionsAsync(ProjectChat chat, ChatOptions options)
    {
        var id = chat.Session.Id;
        await chat.EnsureWritableAsync(_lifetime.Token);
        await UpdateProjectAsync(chat.Root, project => project with
        {
            Sessions = project.Sessions.Select(session => session.Id == id ? session with { Options = options } : session).ToArray()
        });
        chat.SetOptions(options);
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
