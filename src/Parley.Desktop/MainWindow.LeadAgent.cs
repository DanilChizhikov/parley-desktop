using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Configuration;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<Guid, (string Root, LeadCoordinator Run)> _leadRuns = [];
    private readonly Dictionary<Guid, Guid> _leadSelected = [];
    private readonly Dictionary<Guid, string> _leadFilters = [];
    private (Guid Id, LeadSnapshot Snapshot, bool Wide, Guid? Selection, string Filter)? _leadRendered;


    private void BindLeadAgent()
    {
        ActiveChatPane.LeadAgentButton.Click += (_, _) => RunAsync(ConfigureLeadAsync);
        ActiveChatPane.LeadAgentItem.Click += (_, _) => RunAsync(ConfigureLeadAsync);
        LeadTab.SizeChanged += (_, _) => UpdateCardHeaderDensity();
        AutomationProperties.SetName(ActiveChatPane.LeadAgentButton, "Lead Agent");
        AutomationProperties.SetName(LeadTab, "Lead Agent");
        LeadHost.SizeChanged += (_, _) =>
        {
            if (ReferenceEquals(ProjectPane.SelectedItem, LeadTab))
            {
                RenderLeadAgent(Chat);
            }
        };
    }

    private LeadSnapshot? LeadState(ProjectChat? chat)
    {
        if (chat is null)
        {
            return null;
        }

        if (_leadRuns.TryGetValue(chat.Session.Id, out var live))
        {
            return live.Run.Snapshot;
        }

        var prior = _workspace.Find(chat.Root)?.LeadRuns.GetValueOrDefault(chat.Session.Id);
        return prior?.AsInterrupted();
    }

    private bool LeadActive(Guid id)
    {
        ReleaseFinishedLeadOwners();
        return _chats.Find(id)?.PreventRetirement == true;
    }

    private void ReleaseFinishedLeadOwners()
    {
        foreach (var id in _leadRuns.Where(item => item.Value.Run.CanDetach).Select(item => item.Key).ToArray())
        {
            _leadRuns.Remove(id);
            if (_chats.Find(id) is { } owner)
            {
                owner.LeadGenerationChanged = null;
                owner.LeadPinned = false;
            }
        }
    }

    private async Task ConfigureLeadAsync()
    {
        ReleaseFinishedLeadOwners();
        if (Chat is { } currentChat && _leadRuns.TryGetValue(currentChat.Session.Id, out var draining) && !draining.Run.Snapshot.Enabled)
        {
            WorkspaceError.Text = "Lead Agent is still finishing its previous workers. Enable it once the pause has completed.";
            WorkspaceError.IsVisible = true;
            return;
        }
        if (Project is not { } project || Chat is { CanCompose: false } or { IsRunning: true } or { HasBackgroundWork: true } or { HasWorktree: true, WorktreeAvailable: false } ||
            Chat?.Session.ParentChat is not null)
        {
            await LeadUnavailableAsync("Lead Agent requires an editable, idle project chat with a verified working directory, outside another agent run.");
            return;
        }

        var supervisor = ComposerProfile;
        var previous = LeadState(Chat);
        var supervisors = _workspace.ProfilesFor(project).Where(SupervisorAvailable).ToList();
        if (supervisors.Count == 0)
        {
            await LeadUnavailableAsync("Configure an available Claude, Codex or OpenAI-compatible profile to coordinate work.");
            return;
        }

        var profiles = _workspace.ProfilesFor(project).Where(WorkerAvailable).ToList();
        if (profiles.Count == 0)
        {
            await LeadUnavailableAsync("No configured Claude or Codex worker executable is available. OpenAI-compatible providers can supervise, but cannot inspect the project without a separately approved project tool.");
            return;
        }

        var priorSupervisor = previous?.Settings.Supervisor ?? supervisor;
        var supervisorPicker = new ComboBox { ItemsSource = supervisors, ItemTemplate = ChatPaneView.ProviderTemplate,
            SelectedIndex = Math.Max(0, supervisors.FindIndex(item => item.SameAccount(priorSupervisor))) };
        var current = previous?.Settings.Worker ?? (WorkerAvailable(supervisor) ? supervisor : profiles[0]);
        var account = new ComboBox { ItemsSource = profiles, ItemTemplate = ChatPaneView.ProviderTemplate,
            SelectedIndex = Math.Max(0, profiles.FindIndex(item => item.SameAccount(current))) };
        var model = new ComboBox { MinWidth = 220 };
        var custom = new TextBox { PlaceholderText = "Enter an explicit model ID", IsVisible = false };
        var effort = new ComboBox { MinWidth = 160 };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(LeadText("The lead delegates by default. Ask it to make a change itself and it uses the parent chat’s normal permissions, without an extra worker.", "muted"));
        body.Children.Add(LeadText("Supervisor", "label"));
        body.Children.Add(supervisorPicker);
        body.Children.Add(LeadText("Subagent settings", "heading"));
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("118,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            ColumnSpacing = 10, RowSpacing = 8 };
        AddLeadField(fields, 0, "Provider", account);
        AddLeadField(fields, 1, "Model", model);
        var customLabel = AddLeadField(fields, 2, "Custom model", custom);
        AddLeadField(fields, 3, "Effort", effort);
        body.Children.Add(fields);
        body.Children.Add(LeadText("The lead uses the parent chat’s permissions. Direct requests wait for active workers in the same scope. Workers use manual permissions; read-only checks use Plan. Three revisions maximum; workers retire over 70% context or when context is unknown.", "muted small"));

        BackendProfile Profile() => account.SelectedItem is BackendProfile selected && selected.SameAccount(current) ? current
            : account.SelectedItem as BackendProfile ?? supervisor;
        void UpdateEffort()
        {
            var profile = Profile();
            var selected = model.SelectedItem as string;
            var value = selected == "Custom model…" ? custom.Text : selected == "Same as configured" ? profile.Model : selected;
            profile = profile with { Model = value };
            var catalog = _modelCatalogs.GetValueOrDefault(CatalogKey(profile));
            var options = ModelChoice.Levels(profile, catalog).ToList();
            options.Insert(0, "Same as configured");
            effort.ItemsSource = options;
            effort.SelectedItem = options.Contains(profile.Effort ?? string.Empty) ? profile.Effort : options[0];
            effort.IsEnabled = options.Count > 1;
            custom.IsVisible = customLabel.IsVisible = selected == "Custom model…";
        }
        void UpdateModels()
        {
            var profile = Profile();
            var catalog = _modelCatalogs.GetValueOrDefault(CatalogKey(profile));
            var models = new List<string> { "Same as configured" };
            if (catalog is not null)
            {
                models.AddRange(catalog.Models.Select(item => item.Id).Where(id => !string.IsNullOrWhiteSpace(id)));
            }
            if (!string.IsNullOrWhiteSpace(profile.Model) && !models.Contains(profile.Model))
            {
                models.Add(profile.Model);
            }
            models.Add("Custom model…");
            model.ItemsSource = models;
            model.SelectedItem = !string.IsNullOrWhiteSpace(profile.Model) ? profile.Model : models[0];
            UpdateEffort();
        }

        account.SelectionChanged += (_, _) => UpdateModels();
        model.SelectionChanged += (_, _) => UpdateEffort();
        UpdateModels();
        var action = previous is null ? "Enable Lead Agent" : "Save settings and enable";
        while (true)
        {
            var choice = await ChoiceDialog.ShowAsync(this, ("Lead Agent", (Control)body), action, "Cancel");
            if (choice != 0)
            {
                return;
            }
            supervisor = supervisorPicker.SelectedItem as BackendProfile ?? supervisor;
            if (!SupervisorAvailable(supervisor))
            {
                WorkspaceError.Text = "Choose a currently configured supervisor provider.";
                WorkspaceError.IsVisible = true;
                return;
            }
            if (supervisor.SameAccount(ComposerProfile))
            {
                supervisor = supervisor with { Model = ComposerProfile.Model, Effort = ComposerProfile.Effort };
            }
            else if (supervisor.SameAccount(priorSupervisor))
            {
                supervisor = supervisor with { Model = priorSupervisor.Model, Effort = priorSupervisor.Effort };
            }
            var worker = Profile();
            var selectedModel = model.SelectedItem as string;
            var selectedEffort = effort.SelectedItem as string;
            worker = worker with
            {
                Model = selectedModel == "Custom model…" ? custom.Text?.Trim() : selectedModel == "Same as configured" ? worker.Model : selectedModel,
                Effort = selectedEffort == "Same as configured" ? worker.Effort : selectedEffort,
                Persistent = selectedEffort == "Same as configured" && worker.Persistent,
                Ultracode = selectedEffort == "Same as configured" && worker.Ultracode
            };
            if (!WorkerAvailable(worker) || selectedModel == "Custom model…" && string.IsNullOrWhiteSpace(worker.Model))
            {
                WorkspaceError.Text = "Choose a valid configured worker profile and model.";
                WorkspaceError.IsVisible = true;
                return;
            }

            var chat = Chat;
            if (chat is null || chat.IsDraft)
            {
                var pending = chat?.Session;
                chat = await OpenDraftCoreAsync(project, (supervisor, ComposerMode, PromptInput.Text ?? string.Empty),
                    (pending?.RolePreset, null, pending));
            }
            await chat.EnsureWritableAsync(_lifetime.Token);
            if (_leadRuns.ContainsKey(chat.Session.Id) && !chat.Session.Profile.SameAccount(supervisor))
            {
                WorkspaceError.Text = "Stop Lead Agent before changing its provider.";
                WorkspaceError.IsVisible = true;
                return;
            }
            var settings = new LeadSettings(supervisor, worker);
            if (!_leadRuns.ContainsKey(chat.Session.Id))
            {
                if (!await PrepareLeadParentAsync(chat, supervisor, ComposerMode))
                {
                    return;
                }
                var refreshed = await _store.ReadAsync(_lifetime.Token);
                _workspace = refreshed with { SelectedProject = _workspace.SelectedProject };
            }
            var coordinator = GetLeadRun(chat, settings);
            coordinator.Configure(settings);
            ProjectPane.SelectedItem = ChatTab;
            RenderLeadAgent(chat);
            return;
        }
    }

    private Task<int> LeadUnavailableAsync(string message) =>
        ChoiceDialog.ShowAsync(this, ("Subagents are unavailable", message), "OK");

    private bool SupervisorAvailable(BackendProfile profile) => BackendFactory.SupportsLead(profile) &&
        (profile.Kind is not (BackendKind.Claude or BackendKind.Codex) || WorkerAvailable(profile)) &&
        (profile.Kind != BackendKind.OpenAi || _previewDirectory is not null ||
            _workspace.BackendProfiles.Any(item => item.SameAccount(profile)));

    private bool WorkerAvailable(BackendProfile profile)
    {
        if (profile.Kind is not (BackendKind.Claude or BackendKind.Codex))
        {
            return false;
        }
        if (_previewDirectory is not null)
        {
            return StartScenario is PreviewScenario.Lead or PreviewScenario.LeadSetup ? profile.Kind == BackendKind.Codex : true;
        }
        try
        {
            var executable = profile.Kind == BackendKind.Claude ? "claude" : "codex";
            _ = CliLocator.Find(profile.Executable, executable);
            return true;
        }
        catch (AgentBackendException)
        {
            return false;
        }
    }

    private async Task<bool> PrepareLeadParentAsync(ProjectChat chat, BackendProfile profile, PermissionMode mode)
    {
        if (chat.Session.ForkBackendSessionId is not null)
        {
            WorkspaceError.Text = "Open the pending native fork with a normal chat turn before enabling Lead Agent.";
            WorkspaceError.IsVisible = true;
            return false;
        }
        if (chat.Outbox.Items.Count != 0 || chat.HasBackgroundWork)
        {
            WorkspaceError.Text = "Finish the parent chat’s pending or background work before enabling Lead Agent.";
            WorkspaceError.IsVisible = true;
            return false;
        }
        if (_previewDirectory is not null)
        {
            chat.SetMcpConsent(false);
        }
        else if (chat.NeedsMcpConsent(PermissionMode.Manual))
        {
            var names = string.Join(", ", chat.Configuration.Servers.Where(name => !chat.Session.Options.DisabledServers.Contains(name, StringComparer.Ordinal)));
            var message = Properties.UiText.Format("AllowMcpMessage", names);
            var title = Properties.UiText.Get("McpServers");
            var choice = await ChoiceDialog.ShowAsync(this, (title, message), Properties.UiText.Get("Approve"), Properties.UiText.Get("SkipMcp"));
            if (choice < 0)
            {
                return false;
            }
            chat.SetMcpConsent(choice == 0);
        }
        // Persist the safe selection before rotating the provider runtime: a crash between writes must not revive bypass.
        if (!ComposerModes(profile.Kind, chat.WorktreeAvailable, chat.ProjectFolders is not null).Contains(mode) ||
            mode == PermissionMode.BypassPermissions && (!chat.Session.Profile.SameAccount(profile) || !chat.WorktreeAvailable))
        {
            mode = PermissionMode.Manual;
        }
        await SaveComposerSelectionAsync(profile, mode);
        var effective = await chat.PrepareLeadParentAsync(profile, mode, _lifetime.Token);
        if (effective != mode)
        {
            await SaveComposerSelectionAsync(profile, effective);
        }
        return true;
    }

    private LeadCoordinator GetLeadRun(ProjectChat chat, LeadSettings settings)
    {
        var id = chat.Session.Id;
        if (_leadRuns.TryGetValue(id, out var current))
        {
            return current.Run;
        }
        var root = chat.Root;
        var previous = LeadState(chat);
        var generation = chat.LeadGeneration ?? throw new InvalidOperationException("Lead ownership is no longer current.");
        Guid? publishedGeneration = previous?.Generation;
        var start = (previous ?? new LeadSnapshot(settings)) with { Generation = generation };
        chat.LeadPinned = true;
        SessionWorktree? shared = chat.HasWorktree ? chat.Worktree : null;
        var persistence = new ChatPersistence(root, _locks, _worktrees);
        var lease = new LeadExecutionLease((root, chat.WorkingDirectory), token => chat.ProjectFolders is { } folders
            ? folders.AcquireWithAsync(cancellation => persistence.LockLeadAsync(shared, cancellation), token)
            : persistence.LockLeadAsync(shared, token));
        var language = LeadLanguage.Read(root);
        LeadCoordinator? coordinator = null;
        var services = (
            (Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>>)(async (turn, token) =>
            {
                await VerifyLeadOwnerAsync(chat, generation, token);
                var item = turn.Request;
                var allowed = item.Mode is not (PermissionMode.Plan or PermissionMode.DontAsk);
                var capture = new LeadPlanCapture(item.Id, turn.Existing, allowed);
                var prompt = LeadLanguage.Apply(LeadPrompts.Supervisor(item.Prompt, turn.Existing, allowed), language);
                var submission = new ChatSubmission(prompt, item.Supervisor ?? chat.Session.Profile, item.Mode)
                {
                    LeadRequestId = item.Id, PresentationPrompt = item.Prompt, Options = chat.Session.Options
                };
                return await chat.ExecuteLeadSupervisorAsync(submission, capture, token, coordinator!.DispatchToken);
            }),
            (Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>>)((call, started, token) =>
                ExecuteOwnedLeadWorkerAsync(chat, (generation, shared), (call, started), token)),
            (Func<LeadSnapshot, Task>)(async snapshot =>
            {
                await chat.LeadOwnershipGate.WaitAsync(CancellationToken.None);
                try
                {
                    // A verified native catalog transition carries the ledger to the newly acquired runtime.
                    await PublishLeadAsync(chat, publishedGeneration, snapshot with { Generation = generation });
                    publishedGeneration = generation;
                }
                finally
                {
                    chat.LeadOwnershipGate.Release();
                }
            }),
            (Func<CancellationToken, Task<IDisposable>>)(async token =>
            {
                await VerifyLeadOwnerAsync(chat, generation, token);
                return await lease.EnterAsync(token);
            }));
        coordinator = new LeadCoordinator(start, services, _lifetime.Token, chat.WorkingDirectory);
        chat.LeadGenerationChanged = next =>
        {
            generation = next;
            coordinator.UpdateGeneration(next);
        };
        _leadRuns.Add(id, (root, coordinator));
        return coordinator;
    }

    private async Task<bool> TrySendLeadAsync(string text)
    {
        var trimmed = text.Trim();
        const string command = "/lead-agent";
        var requested = trimmed.Equals(command, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(command + " ", StringComparison.OrdinalIgnoreCase);
        if (requested && LeadState(Chat)?.Enabled != true)
        {
            await ConfigureLeadAsync();
            if (LeadState(Chat)?.Enabled != true)
            {
                return true;
            }
        }
        if (Chat is not { } chat || !_leadRuns.TryGetValue(chat.Session.Id, out var live))
        {
            return requested;
        }
        if (!live.Run.Snapshot.Enabled)
        {
            if (!live.Run.CanDetach && trimmed != "/clear")
            {
                WorkspaceError.Text = "Lead Agent is finishing its active work. Wait until the pause is complete to send an ordinary request.";
                WorkspaceError.IsVisible = true;
                return true;
            }
            return requested;
        }
        if (trimmed.Equals("stop orchestrating", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("stop lead-agent", StringComparison.OrdinalIgnoreCase))
        {
            _ = StopLeadRunAsync(chat, live.Run);
            ClearLeadDraft(chat);
            return true;
        }
        if (trimmed == "/clear")
        {
            return false;
        }
        var supervisor = ComposerProfile;
        if (!chat.Session.Profile.SameAccount(supervisor))
        {
            WorkspaceError.Text = "Stop Lead Agent before changing its provider.";
            WorkspaceError.IsVisible = true;
            return true;
        }
        if (ComposerAttachments.Count > 0)
        {
            WorkspaceError.Text = "Lead Agent currently accepts text requests. Remove attachments or use a standard chat.";
            WorkspaceError.IsVisible = true;
            return true;
        }
        await chat.EnsureWritableAsync(_lifetime.Token);
        var request = requested ? trimmed[command.Length..].Trim() : text;
        if (!string.IsNullOrWhiteSpace(request))
        {
            live.Run.Submit(request, ComposerMode, supervisor);
        }
        ClearLeadDraft(chat);
        return true;
    }

    private void ClearLeadDraft(ProjectChat chat)
    {
        PromptInput.Text = null;
        chat.Draft = null;
        _emptyDrafts[chat.Root] = null;
        _drafts[chat.Session.Id] = string.Empty;
        ScheduleDraftSave();
    }

    private async Task PublishLeadAsync(ProjectChat owner, Guid? previousGeneration, LeadSnapshot snapshot)
    {
        try
        {
            var updated = await _store.UpdateCheckedAsync(state =>
            {
                var project = state.Find(owner.Root) ?? throw new InvalidOperationException("Lead ownership is no longer current.");
                var prior = project.LeadRuns.GetValueOrDefault(owner.Session.Id);
                if (prior?.Generation != previousGeneration && prior?.Generation != snapshot.Generation)
                {
                    throw new InvalidOperationException("Lead ownership is no longer current.");
                }
                var states = new Dictionary<Guid, LeadSnapshot>(project.LeadRuns) { [owner.Session.Id] = snapshot };
                return state.Put(project with { LeadRuns = states });
            }, token => VerifyLeadOwnerAsync(owner, snapshot.Generation!.Value, token), CancellationToken.None);
            _workspace = updated with { SelectedProject = _workspace.SelectedProject };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning($"Could not persist lead state: {error.GetType().Name}");
            if (!_closing)
            {
                WorkspaceError.Text = "Could not save the Lead Agent ledger. Work was stopped.";
                WorkspaceError.IsVisible = true;
                if (_leadRuns.TryGetValue(owner.Session.Id, out var failed))
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (_leadRuns.TryGetValue(owner.Session.Id, out var current) && ReferenceEquals(current.Run, failed.Run))
                        {
                            _ = StopLeadRunAsync(owner, failed.Run);
                        }
                    });
                }
            }
            throw;
        }
        if (!_closing)
        {
            RenderLeadAgent(Chat);
            RefreshSplit(owner);
            RefreshAgentGraph(Chat);
        }
    }

    private async ValueTask VerifyLeadOwnerAsync(ProjectChat owner, Guid generation, CancellationToken token)
    {
        if (!owner.LeadPinned || !ReferenceEquals(_chats.Find(owner.Session.Id), owner) || owner.LeadGeneration != generation)
        {
            throw new InvalidOperationException("Lead ownership is no longer current.");
        }
        await owner.EnsureWritableAsync(token);
    }

    private async Task<LeadWorkerReport> ExecuteOwnedLeadWorkerAsync(ProjectChat owner,
        (Guid Generation, SessionWorktree? Worktree) scope, (LeadWorkerCall Call, Action<Guid> Started) invocation,
        CancellationToken token)
    {
        await VerifyLeadOwnerAsync(owner, scope.Generation, token);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var watcher = WatchLeadOwnerAsync(owner, scope.Generation, lifetime);
        try
        {
            return await ExecuteLeadWorkerAsync((owner, scope.Generation, scope.Worktree), invocation, lifetime.Token);
        }
        finally
        {
            lifetime.Cancel();
            await watcher;
        }
    }

    private async Task WatchLeadOwnerAsync(ProjectChat owner, Guid generation, CancellationTokenSource lifetime)
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                await Task.Delay(500, lifetime.Token);
                await VerifyLeadOwnerAsync(owner, generation, lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            lifetime.Cancel();
        }
    }

    private async Task<LeadWorkerReport> ExecuteLeadWorkerAsync((ProjectChat Owner, Guid Generation, SessionWorktree? Worktree) ownership,
        (LeadWorkerCall Call, Action<Guid> Started) invocation, CancellationToken token)
    {
        var (call, started) = invocation;
        var scope = (ownership.Owner.Root, Parent: ownership.Owner.Session.Id, ownership.Worktree);
        if (_workspace.Find(scope.Root) is not { } project ||
            project.Sessions.FirstOrDefault(item => item.Id == scope.Parent) is not { } parent)
        {
            throw new InvalidOperationException("The lead chat is unavailable.");
        }
        var readOnly = call.Reviewer || call.Task.ReadOnly;
        SavedSession? saved = call.Resume is { } prior
            ? project.Sessions.FirstOrDefault(item => item.Id == prior && item.ParentChat == scope.Parent)
            : null;
        if (call.Resume is not null && saved is null)
        {
            throw new InvalidOperationException("The previous worker session is unavailable.");
        }
        if (saved is not null && (!saved.Profile.SameAccount(call.Profile) || saved.Profile.Model != call.Profile.Model ||
            saved.Profile.Effort != call.Profile.Effort || saved.LeadReadOnly != readOnly ||
            saved.Mode != (readOnly ? PermissionMode.Plan : PermissionMode.Manual)))
        {
            throw new InvalidOperationException("The assigned worker's configuration changed.");
        }

        if (saved is null)
        {
            var configuration = await _configurations.LoadAsync(scope.Root, token);
            var persistence = new ChatPersistence(scope.Root, _locks, _worktrees);
            var options = (configuration.Skills, scope.Worktree);
            var created = await persistence.CreateLeadWorkerAsync(call.Profile, options, token);
            var chatOptions = parent.Options with { AutoSkills = [] };
            saved = created with
            {
                ParentChat = scope.Parent, Title = SavedSession.TitleFromPrompt(call.Reviewer ? "Review: " + call.Task.Title : call.Task.Title),
                Mode = readOnly ? PermissionMode.Plan : PermissionMode.Manual, LeadReadOnly = readOnly,
                Options = chatOptions, PendingAutoSkills = [], Role = null, RolePreset = null
            };
            try
            {
                await UpdateProjectAsync(scope.Root, project => project with { Sessions = [.. project.Sessions, saved] }, token);
            }
            catch
            {
                await persistence.DiscardCreatedAsync(created);
                throw;
            }
        }

        var selection = (scope.Root, saved, (ProjectConfiguration?)null);
        await OpenSelectedChatAsync(selection, token);
        await VerifyLeadOwnerAsync(ownership.Owner, ownership.Generation, token);
        var worker = _chats.Find(saved.Id) ?? throw new InvalidOperationException("The assigned worker could not be opened.");
        worker.SetMcpConsent(false);
        worker.Transcript.Usage.ClearContext();
        started(saved.Id);
        var execution = worker.ExecuteLeadAsync(call.Prompt, call.Lease, token);
        if (!_closing)
        {
            RenderWorkspace();
        }
        var result = await execution;
        decimal? context = null;
        if (worker.Session.Profile.Kind != BackendKind.OpenAi &&
            worker.Transcript.Usage.Context is { WindowTokens: > 0, UsedTokens: >= 0 } usage &&
            !worker.Transcript.Lines.Any(line => line.Code == "codex_context_compacted"))
        {
            context = 100m * usage.UsedTokens / usage.WindowTokens;
        }
        return new LeadWorkerReport(saved.Id, result.Status, result.Text, context);
    }

    private async Task StopLeadRunAsync(ProjectChat owner, LeadCoordinator coordinator)
    {
        try
        {
            await coordinator.StopAsync();
            ReleaseFinishedLeadOwners();
            if (!_closing)
            {
                RenderLeadAgent(Chat);
                RefreshSplit(owner);
                RefreshAgentGraph(Chat);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Could not finish Lead Agent pause: {error.GetType().Name}");
            if (!_closing)
            {
                WorkspaceError.Text = "Could not finish pausing Lead Agent. Inspect the ledger before continuing.";
                WorkspaceError.IsVisible = true;
            }
        }
    }

    private void StopLeadRuns()
    {
        var runs = _leadRuns.Values.ToArray();
        for (var i = 0; i < runs.Length; i++)
        {
            _ = runs[i].Run.StopAsync();
        }
    }

    private async Task FinishLeadRunsAsync()
    {
        var runs = _leadRuns.Values.ToArray();
        await Task.WhenAll(runs.Select(run => run.Run.WaitAsync()));
    }

    private void RenderLeadAgent(ProjectChat? chat)
    {
        var snapshot = LeadState(chat);
        var enabled = snapshot?.Enabled == true;
        ActiveChatPane.LeadAgentButton.Classes.Set("plan", enabled);
        ActiveChatPane.LeadAgentButton.IsEnabled = chat?.CanCompose != false && !IsOpeningChat && !_busyVisible;
        ActiveChatPane.LeadStatusHost.IsVisible = snapshot is not null;
        var tabVisible = snapshot is not null;
        if (LeadTab.IsVisible != tabVisible)
        {
            LeadTab.IsVisible = tabVisible;
            UpdateCardHeaderDensity();
        }
        if (chat is null || snapshot is null)
        {
            ActiveChatPane.LeadConversationHost.IsVisible = false;
            ActiveChatPane.LeadConversationHost.Children.Clear();
            ActiveChatPane.LeadConversationHost.Tag = null;
            ActiveChatPane.LeadStatusHost.Content = null;
            LeadHost.Content = null;
            _leadRendered = null;
            if (ReferenceEquals(ProjectPane.SelectedItem, LeadTab))
            {
                ProjectPane.SelectedItem = ChatTab;
            }
            return;
        }

        var id = chat.Session.Id;
        RenderLeadConversation(chat, snapshot, ActiveChatPane);
        var completed = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Accepted);
        var running = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Running);
        var blocked = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Blocked);
        var reviewing = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Review);
        var activeReviews = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Review &&
            _leadRuns.TryGetValue(id, out var current) && current.Run.IsExecuting(row.Id));
        RenderLeadStrip(chat, snapshot, ActiveChatPane);
        if (!ReferenceEquals(ProjectPane.SelectedItem, LeadTab))
        {
            return;
        }

        var wide = LeadHost.Bounds.Width >= 800;
        var filter = _leadFilters.GetValueOrDefault(id, "All");
        var rows = snapshot.Tasks.Where(row => filter == "All" || row.Status.ToString() == filter).ToArray();
        var selected = rows.FirstOrDefault(row => row.Id == _leadSelected.GetValueOrDefault(id)) ?? rows.FirstOrDefault();
        var rendered = (id, snapshot, wide, selected?.Id, filter);
        if (_leadRendered is { } last && last == rendered)
        {
            return;
        }
        _leadRendered = rendered;
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14, 12, 14, 12) };
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        toolbar.Children.Add(LeadButton("Settings", () => RunAsync(ConfigureLeadAsync)));
        toolbar.Children.Add(LeadButton("Back to chat", () => ProjectPane.SelectedItem = ChatTab));
        panel.Children.Add(toolbar);
        var title = snapshot.Requests.FirstOrDefault()?.Prompt;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        heading.Children.Add(LeadText(title is null ? "Lead Agent" : SavedSession.TitleFromPrompt(title), "title"));
        var modeTag = LeadTag(enabled ? "Lead mode on" : "Lead mode off", enabled ? "info" : "muted");
        Grid.SetColumn(modeTag, 1);
        heading.Children.Add(modeTag);
        panel.Children.Add(heading);
        panel.Children.Add(LeadText("Delegate by default · direct work when requested", "muted small"));
        panel.Children.Add(LeadText($"Subagents: {ProfileLabel(snapshot.Settings.Worker)}  ·  Context window: reported by provider  ·  Language: project or user", "small muted"));
        var overview = new StackPanel { Spacing = 8 };
        var overviewTitle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        overviewTitle.Children.Add(LeadText($"{completed} / {snapshot.Tasks.Count} tasks accepted", "label"));
        var retired = LeadText($"{snapshot.Tasks.Sum(row => row.RetiredAgents.Count)} retired · 70% context limit", "caption muted");
        Grid.SetColumn(retired, 1);
        overviewTitle.Children.Add(retired);
        overview.Children.Add(overviewTitle);
        var progress = new ProgressBar { Minimum = 0, Maximum = Math.Max(1, snapshot.Tasks.Count), Value = completed, Height = 5 };
        progress.Classes.Add("lead-progress");
        overview.Children.Add(progress);
        var counts = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8 };
        counts.Children.Add(LeadTag($"{completed} accepted", "success"));
        counts.Children.Add(LeadTag($"{running} running", "working"));
        counts.Children.Add(LeadTag($"{reviewing} in review", "plan"));
        counts.Children.Add(LeadTag($"{snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Queued)} queued", "muted"));
        counts.Children.Add(LeadTag($"{blocked} blocked", "warning"));
        overview.Children.Add(counts);
        overview.Children.Add(LeadText(snapshot.Requests.Any(request => request.Planning) ? "Lead requests queued or processing…"
            : running + activeReviews > 0 ? "Independent workers are processing their assigned tasks."
            : !enabled && completed < snapshot.Tasks.Count ? "Lead Agent is paused. Enable it to dispatch queued work."
            : blocked > 0 ? "A decision is needed. Other independent tasks can continue."
            : "No workers are running.", "small muted"));
        panel.Children.Add(LeadCard(overview));
        for (var i = 0; i < snapshot.Tasks.Count; i++)
        {
            var row = snapshot.Tasks[i];
            if (row.Status == LeadTaskStatus.Blocked)
            {
                panel.Children.Add(BuildLeadBlocked(chat, row));
            }
        }
        for (var i = 0; i < snapshot.Requests.Count; i++)
        {
            var request = snapshot.Requests[i];
            if (i == 0 && !request.Planning && request.Error is null)
            {
                continue;
            }
            var requestPanel = new StackPanel { Spacing = 4 };
            requestPanel.Children.Add(LeadText(request.Prompt, "label"));
            requestPanel.Children.Add(LeadText(request.Planning ? "Lead request queued or processing…" : request.Error ?? (request.Direct ? "Handled directly in chat" : "Tasks added to ledger"), request.Error is null ? "small muted" : "small danger"));
            if (request.Error is not null && enabled && _leadRuns.TryGetValue(id, out var requestRun))
            {
                requestPanel.Children.Add(LeadButton("Retry request", () => requestRun.Run.Retry(request.Id, string.Empty, ComposerMode, ComposerProfile)));
            }
            panel.Children.Add(LeadCard(requestPanel));
        }
        var ledgerHeader = new StackPanel { Spacing = 5 };
        ledgerHeader.Children.Add(LeadText("Task ledger", "heading"));
        var filters = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 4 };
        string[] options = ["All", "Running", "Review", "Blocked", "Accepted", "Queued"];
        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];
            var button = LeadButton(option, () =>
            {
                _leadFilters[id] = option;
                RenderLeadAgent(chat);
            });
            button.Classes.Add("lead-filter");
            button.Classes.Set("selected", option == filter);
            filters.Children.Add(button);
        }
        ledgerHeader.Children.Add(filters);
        panel.Children.Add(ledgerHeader);
        var table = new StackPanel { Spacing = 0 };
        if (wide)
        {
            var columnHeader = new Border { Padding = new Thickness(9, 7), Child = LeadTableHeader() };
            columnHeader.Classes.Add("lead-table-header");
            table.Children.Add(columnHeader);
        }
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var context = row.Context is { } percentage ? $"{percentage:0.#}%" : row.AgentId is null ? "—" : "unknown";
            if (row.ContextRetired && row.Status != LeadTaskStatus.Accepted)
            {
                context += " · retire";
            }
            Control content = wide ? LeadTableRow(row, Path.GetFileName(chat.Root), context)
                : LeadCompactRow(row, Path.GetFileName(chat.Root), context);
            var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8), Margin = new Thickness(0) };
            button.Classes.Add("lead-row");
            button.Classes.Set("selected", row.Id == selected?.Id);
            button.Click += (_, _) =>
            {
                _leadSelected[id] = row.Id;
                RenderLeadAgent(chat);
            };
            table.Children.Add(button);
        }
        if (rows.Length > 0)
        {
            var tableFrame = new Border { Child = table, ClipToBounds = true, CornerRadius = new CornerRadius(8) };
            tableFrame.Classes.Add("lead-table");
            panel.Children.Add(tableFrame);
        }
        if (selected is not null)
        {
            panel.Children.Add(BuildLeadDetails(chat, selected));
        }
        if (rows.Length == 0)
        {
            panel.Children.Add(LeadText("No tasks in this state. Send a request in Chat to start.", "muted"));
        }

        var footer = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5, Margin = new Thickness(14, 4) };
        footer.Children.Add(LeadText("Local workspace ledger · not committed", "muted small"));
        footer.Children.Add(LeadButton("Copy ledger", () => RunAsync(async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(LeadLedger(chat.Root, snapshot));
            }
        })));
        if (enabled && _leadRuns.TryGetValue(id, out var coordinator))
        {
            footer.Children.Add(LeadButton("Stop orchestrating", () => _ = StopLeadRunAsync(chat, coordinator.Run)));
        }
        else
        {
            footer.Children.Add(LeadButton("Enable Lead Agent", () => RunAsync(ConfigureLeadAsync)));
        }
        var scroll = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var frame = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        frame.Children.Add(scroll);
        var footerFrame = new Border { Child = footer };
        footerFrame.Classes.Add("lead-footer");
        Grid.SetRow(footerFrame, 1);
        frame.Children.Add(footerFrame);
        LeadHost.Content = frame;
    }

    private void RenderLeadStrip(ProjectChat chat, LeadSnapshot snapshot, ChatPaneView pane)
    {
        var accepted = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Accepted);
        var blocked = snapshot.Tasks.Count(row => row.Status == LeadTaskStatus.Blocked);
        var active = snapshot.Tasks.Count(row => _leadRuns.TryGetValue(chat.Session.Id, out var current) && current.Run.IsExecuting(row.Id));
        var summary = LeadText($"Lead Agent · {(snapshot.Enabled ? "On" : "Off")} · {accepted}/{snapshot.Tasks.Count} accepted · {active} active · {blocked} blocked", "small");
        var open = LeadButton("Open run", () => RunAsync(async () =>
        {
            if (!ReferenceEquals(chat, Chat))
            {
                await FocusSplitPaneAsync(chat, send: false);
            }
            ProjectPane.SelectedItem = LeadTab;
        }));
        var strip = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(open, 1);
        strip.Children.Add(summary);
        strip.Children.Add(open);
        var banner = new Border { Padding = new Thickness(8), Child = strip };
        banner.Classes.Add("strip-bar");
        pane.LeadStatusHost.IsVisible = true;
        pane.LeadStatusHost.Content = banner;
    }

    private void RenderLeadConversation(ProjectChat chat, LeadSnapshot snapshot, ChatPaneView pane)
    {
        var host = pane.LeadConversationHost;
        host.IsVisible = snapshot.Requests.Count > 0;
        if (!host.IsVisible)
        {
            return;
        }
        pane.ChatLanding.IsVisible = false;
        if (host.Tag is ValueTuple<Guid, LeadSnapshot> displayed && displayed == (chat.Session.Id, snapshot))
        {
            return;
        }
        host.Tag = (chat.Session.Id, snapshot);
        host.Children.Clear();
        var context = new Parley.Desktop.Chat.Blocks.TranscriptContext(chat.WorkingDirectory);
        host.Children.Add(LeadText("Lead Agent · task ledger", "caption muted"));
        for (var i = 0; i < snapshot.Requests.Count; i++)
        {
            var request = snapshot.Requests[i];
            var rows = snapshot.Tasks.Where(task => task.RequestId == request.Id).ToArray();
            var accepted = rows.Count(task => task.Status == LeadTaskStatus.Accepted);
            if (request.NativeTurn)
            {
                if (request.Direct && !request.Planning && request.Error is null)
                {
                    continue;
                }
                var summary = new StackPanel { Spacing = 4 };
                summary.Children.Add(LeadText(request.Prompt, "label"));
                summary.Children.Add(LeadText(request.Planning ? "Lead request queued or processing" :
                    request.Error ?? $"{accepted}/{rows.Length} delegated tasks accepted", request.Error is null ? "small muted" : "small danger"));
                for (var j = 0; j < rows.Length; j++)
                {
                    var row = rows[j];
                    summary.Children.Add(LeadText($"{row.Title} · {row.Status}", "small"));
                    if (row.Status == LeadTaskStatus.Accepted && !string.IsNullOrWhiteSpace(row.Result))
                    {
                        summary.Children.Add(LeadText(row.Result, "small muted"));
                    }
                }
                host.Children.Add(LeadCard(summary));
            }
            else
            {
                var user = new ChatLine("SpeakerUser") { TurnId = request.Id };
                user.Content.Append(request.Prompt);
                host.Children.Add(new ChatMessageView(user, context));
                var reply = new ChatLine("SpeakerParley") { TurnId = request.Id };
                if (request.Planning)
                {
                    reply.Content.Append("I'm preparing worker tasks.");
                }
                else if (request.Error is not null)
                {
                    reply.Content.Append(request.Error);
                }
                else
                {
                    reply.Content.Append($"Delegated {rows.Length} task(s). {accepted} accepted.");
                    for (var j = 0; j < rows.Length; j++)
                    {
                        var row = rows[j];
                        reply.Content.AppendLine().Append("• ").Append(row.Title).Append(" — ").Append(row.Status);
                        if (row.Status == LeadTaskStatus.Accepted && !string.IsNullOrWhiteSpace(row.Result))
                        {
                            reply.Content.AppendLine().Append(row.Result);
                        }
                    }
                }
                host.Children.Add(new ChatMessageView(reply, context));
            }
            for (var j = 0; j < rows.Length; j++)
            {
                if (rows[j].Status == LeadTaskStatus.Blocked)
                {
                    host.Children.Add(BuildLeadBlocked(chat, rows[j]));
                }
            }
        }
        host.Children.Add(LeadButton("Open run", () => RunAsync(async () =>
        {
            if (!ReferenceEquals(chat, Chat))
            {
                await FocusSplitPaneAsync(chat, send: false);
            }
            ProjectPane.SelectedItem = LeadTab;
        })));
    }

    private Border BuildLeadBlocked(ProjectChat chat, LeadTaskEntry row)
    {
        var body = new StackPanel { Spacing = 5 };
        body.Children.Add(LeadText(row.Title, "label"));
        body.Children.Add(LeadText(row.Feedback ?? "A decision is required.", "small"));
        body.Children.Add(LeadText(LeadState(chat)?.Enabled == true ? "Other independent agents can continue." :
            "Enable Lead Agent to continue queued work.", "small muted"));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        if (row.Revisions < 3 && _leadRuns.TryGetValue(chat.Session.Id, out var live) && live.Run.Snapshot.Enabled)
        {
            actions.Children.Add(LeadButton("Answer / retry", () => RunAsync(() => AnswerLeadAsync(live.Run, row))));
        }
        else if (row.Revisions >= 3)
        {
            body.Children.Add(LeadText("Revision limit reached. Send a new scoped request to reconsider the approach.", "warning small"));
        }
        actions.Children.Add(LeadButton("View task", () => RunAsync(async () =>
        {
            if (!ReferenceEquals(chat, Chat))
            {
                await FocusSplitPaneAsync(chat, send: false);
            }
            _leadSelected[chat.Session.Id] = row.Id;
            _leadFilters[chat.Session.Id] = "All";
            ProjectPane.SelectedItem = LeadTab;
            RenderLeadAgent(chat);
        })));
        body.Children.Add(actions);
        var card = LeadCard(body);
        card.Classes.Add("lead-blocked");
        return card;
    }

    private async Task AnswerLeadAsync(LeadCoordinator run, LeadTaskEntry row)
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(LeadText(row.Feedback ?? "Describe the correction.", "small muted"));
        var input = new TextBox { AcceptsReturn = true, MinHeight = 100, TextWrapping = TextWrapping.Wrap,
            PlaceholderText = "Answer the open question or describe the correction" };
        body.Children.Add(input);
        var answer = await ChoiceDialog.ShowAsync(this, ("Continue blocked task", (Control)body), "Continue", "Cancel");
        if (answer == 0 && !string.IsNullOrWhiteSpace(input.Text))
        {
            run.Retry(row.Id, input.Text);
        }
    }

    private static TextBlock AddLeadField(Grid fields, int row, string label, Control input)
    {
        var text = LeadText(label, "label");
        Grid.SetRow(text, row);
        Grid.SetRow(input, row);
        Grid.SetColumn(input, 1);
        fields.Children.Add(text);
        fields.Children.Add(input);
        return text;
    }

    private Control BuildLeadDetails(ProjectChat chat, LeadTaskEntry row)
    {
        var details = new StackPanel { Spacing = 8 };
        details.Children.Add(LeadText(row.Title, "heading"));
        details.Children.Add(LeadText($"{row.Role} · {row.Status} · {(row.Worker is null ? "not assigned" : ProfileLabel(row.Worker))}", "small muted"));
        details.Children.Add(LeadText("Brief", "label"));
        details.Children.Add(LeadText(row.Brief, "small"));
        details.Children.Add(LeadText("Files: " + (row.Files.Count == 0 ? "*" : string.Join(", ", row.Files)), "small muted"));
        details.Children.Add(LeadText("Dependencies: " + (row.Dependencies.Count == 0 ? "None" : string.Join(", ", row.Dependencies.Select(dependency =>
            LeadState(chat)?.Tasks.FirstOrDefault(task => task.Id == dependency)?.Title ?? dependency.ToString()))), "small muted"));
        details.Children.Add(LeadText("Result / report", "label"));
        details.Children.Add(LeadText(row.Result ?? "No report yet.", "small"));
        if (row.Feedback is not null)
        {
            details.Children.Add(LeadText("Independent review / open decision", "label"));
            details.Children.Add(LeadText(row.Feedback, "small"));
        }
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        if (row.AgentId is { } agent)
        {
            actions.Children.Add(LeadButton("Open worker", () => RunAsync(() => SelectSessionAsync(chat.Root, agent))));
        }
        if (row.ReviewerId is { } reviewer)
        {
            actions.Children.Add(LeadButton("Open independent review", () => RunAsync(() => SelectSessionAsync(chat.Root, reviewer))));
        }
        for (var i = 0; i < row.RetiredAgents.Count; i++)
        {
            var retired = row.RetiredAgents[i];
            actions.Children.Add(LeadButton("Open retired " + retired.ToString("N")[..8], () => RunAsync(() => SelectSessionAsync(chat.Root, retired))));
        }
        if (row.Status == LeadTaskStatus.Blocked && row.Revisions < 3 &&
            _leadRuns.TryGetValue(chat.Session.Id, out var live) && live.Run.Snapshot.Enabled)
        {
            actions.Children.Add(LeadButton("Answer / retry", () => RunAsync(() => AnswerLeadAsync(live.Run, row))));
        }
        else if (row.Status == LeadTaskStatus.Blocked && row.Revisions >= 3)
        {
            details.Children.Add(LeadText("Revision limit reached. Rethink the approach or send a new independently scoped request.", "danger small"));
        }
        details.Children.Add(actions);
        return LeadCard(details);
    }

    private static Grid LeadTableGrid() => new()
    {
        ColumnDefinitions = new ColumnDefinitions("2.1*,1.3*,0.95*,0.8*,1*,2.1*"), ColumnSpacing = 8
    };

    private static Grid LeadTableHeader()
    {
        var grid = LeadTableGrid();
        string[] names = ["Task / Project", "Agent", "Status", "Revisions", "Context", "Result"];
        for (var i = 0; i < names.Length; i++)
        {
            var text = LeadText(names[i], "caption muted");
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }

    private static Grid LeadTableRow(LeadTaskEntry row, string project, string context)
    {
        var grid = LeadTableGrid();
        var task = new StackPanel { Spacing = 2 };
        task.Children.Add(LeadText(row.Title, "small strong"));
        task.Children.Add(LeadText(project, "caption muted"));
        var agent = new StackPanel { Spacing = 2 };
        agent.Children.Add(LeadText(row.AgentId?.ToString("N")[..8] ?? "—", "small mono"));
        if (row.Worker is { } worker)
        {
            agent.Children.Add(LeadText(worker.Model ?? worker.DisplayName, "caption muted"));
        }
        var capacity = new StackPanel { Spacing = 3 };
        capacity.Children.Add(LeadText(context, "small mono"));
        if (row.Context is { } percentage)
        {
            var progress = new ProgressBar { Maximum = 100, Value = (double)Math.Clamp(percentage, 0m, 100m), Height = 4 };
            progress.Classes.Add(percentage > 70 ? "lead-context-warning" : "lead-context");
            capacity.Children.Add(progress);
        }
        var result = PreviewResult(row.Feedback ?? row.Result);
        Control[] cells = [task, agent, LeadTag(row.Status.ToString(), StatusTone(row.Status)),
            LeadText($"{row.Revisions}/3", "small mono"), capacity, LeadText(result, "small muted")];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }

    private static StackPanel LeadCompactRow(LeadTaskEntry row, string project, string context)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(LeadText(row.Title, "label"));
        panel.Children.Add(LeadText(project, "caption muted"));
        var stats = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 4 };
        stats.Children.Add(LeadTag(row.Status.ToString(), StatusTone(row.Status)));
        stats.Children.Add(LeadText($"Agent {row.AgentId?.ToString("N")[..8] ?? "—"} · Revisions {row.Revisions}/3 · Context {context}", "small muted"));
        panel.Children.Add(stats);
        panel.Children.Add(LeadText(PreviewResult(row.Feedback ?? row.Result), "small muted"));
        return panel;
    }

    private static string PreviewResult(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "—";
        }
        var first = text.Split('\n', 2)[0];
        return first.Length > 180 ? first[..180] + "…" : first;
    }

    private static string StatusTone(LeadTaskStatus status) => status switch
    {
        LeadTaskStatus.Accepted => "success",
        LeadTaskStatus.Running => "working",
        LeadTaskStatus.Review => "plan",
        LeadTaskStatus.Blocked => "warning",
        _ => "muted",
    };

    private static Border LeadTag(string text, string tone)
    {
        var tag = new Border { Child = LeadText(text, "caption strong"), Padding = new Thickness(6, 2),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(5) };
        tag.Classes.Add("lead-tag");
        tag.Classes.Add(tone);
        return tag;
    }

    private static Border LeadCard(Control content)
    {
        var card = new Border { Child = content, Padding = new Thickness(12), CornerRadius = new CornerRadius(8) };
        card.Classes.Add("lead-card");
        return card;
    }

    private static TextBlock LeadText(string text, string style)
    {
        var block = Typography.Text(text, style);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    private static Button LeadButton(string title, Action action)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => action();
        return button;
    }

    private static string ProfileLabel(BackendProfile profile) =>
        $"{profile.DisplayName} · {profile.Model ?? "default model"} · {profile.Effort ?? "default effort"}";

    private static string LeadLedger(string root, LeadSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Run: Lead Agent");
        builder.AppendLine("Language: " + (LeadLanguage.Read(root) ?? "user"));
        builder.AppendLine("Subagents: " + ProfileLabel(snapshot.Settings.Worker) + ", context window reported by provider or unknown");
        builder.AppendLine();
        builder.AppendLine("| Project | Task | Agent | Status | Revisions | Context | Result |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
        for (var index = 0; index < snapshot.Tasks.Count; index++)
        {
            var row = snapshot.Tasks[index];
            string[] cells = [Path.GetFileName(root), row.Title, row.AgentId?.ToString() ?? "-", row.Status.ToString().ToLowerInvariant(),
                $"{row.Revisions}/3", row.Context is { } usage ? $"{usage:0.#}%" : "unknown", row.Feedback ?? row.Result ?? "-"];
            builder.AppendLine("| " + string.Join(" | ", cells.Select(cell => cell.Replace('|', ' ').Replace('\n', ' ').Replace('\r', ' '))) + " |");
        }
        return builder.ToString();
    }
}
