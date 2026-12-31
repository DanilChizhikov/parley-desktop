using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Parley.Core;
using Parley.Desktop.Appearance;
using Parley.Desktop.Chat;
using Parley.Desktop.Files;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Settings;
using Parley.Desktop.Workspace;
using ModelCatalogKey = (Parley.Desktop.Workspace.BackendKind Kind, System.Guid Id, string? Endpoint, string? Executable,
    string? ConfigDirectory, Parley.Core.Claude.ClaudeAuthMethod ClaudeAuthentication, Parley.Core.Claude.ClaudeAuthProfile? ClaudeConnection,
    string? SecretReference);

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, string?> _emptyDrafts = new(WorkspacePaths.Comparer);
    private readonly Dictionary<(string Root, Guid? Session), List<ChatAttachment>> _attachments = [];
    private readonly Dictionary<ModelCatalogKey, BackendModelCatalog> _modelCatalogs = [];
    private readonly HashSet<ModelCatalogKey> _modelLoads = [];
    private readonly PlanLimitsCache _planLimits = new();
    private readonly List<ChatAttachment> _noAttachments = [];
    private IReadOnlyList<ChatAttachment> _shownAttachments = [];
    private IReadOnlyList<BackendProfile> _shownProfiles = [];
    private BackendModel[] _shownModels = [];
    private (string Root, Guid? Session) _shownComposer;
    private (string Root, Guid? Session) _shownAttachmentScope;
    private CancellationTokenSource? _suggestionsCancellation;
    private CancellationTokenSource? _draftSaveCancellation;
    private Task _draftSave = Task.CompletedTask;
    private int _highlightedSuggestion = -1;
    private bool _limitsRefreshing;

    private (string Root, Guid? Session) ComposerScope => (Project?.Root ?? string.Empty, Project?.SelectedSession);
    private IReadOnlyList<ChatAttachment> ComposerAttachments =>
        _attachments.TryGetValue(ComposerScope, out var attachments) ? attachments : _noAttachments;

    private BackendProfile ComposerProfile
    {
        get
        {
            var project = Project;
            var current = Chat?.Session.NextProfile ?? Chat?.Session.Profile ?? project?.DraftProfile ?? project?.Profile;
            var profiles = _workspace.ProfilesFor(project);
            var useLast = current is null || current.Kind == BackendKind.None;
            var choice = useLast ? profiles[0] : current!;
            var configured = profiles.FirstOrDefault(profile => profile.SameAccount(choice));
            if (configured != null && configured != choice)
            {
                choice = ModelChoice.From(choice).Apply(configured);
            }
            if (useLast || Chat is null && project?.DraftProfile is null)
            {
                choice = _workspace.LastChoice(choice);
            }
            var catalog = _modelCatalogs.GetValueOrDefault(CatalogKey(choice));
            var normalized = ModelChoice.Normalize(choice, catalog);
            var first = ModelChoice.Levels(normalized, catalog).FirstOrDefault();
            return normalized.Effort == null && first != null ? normalized with { Effort = first } : normalized;
        }
    }

    private PermissionMode ComposerMode
    {
        get
        {
            var mode = Chat?.Session.NextMode ?? Chat?.Session.Mode ?? Project?.DraftMode ?? _workspace.Preferences.DefaultPermission;
            var modes = ComposerModes(ComposerProfile.Kind, Chat?.WorktreeAvailable == true, Project?.IsMultiFolder == true);
            return Array.IndexOf(modes, mode) >= 0 ? mode : PermissionMode.Manual;
        }
    }

    internal static PermissionMode[] ComposerModes(BackendKind kind, bool worktree, bool multiFolder = false) => (kind, worktree) switch
    {
        (BackendKind.Codex, _) when !ProjectFolderAccess.AllowsAcceptEdits(kind, multiFolder) => LegacySharedCodexModes,
        (BackendKind.Claude, true) => ClaudeWorktreeModes,
        (BackendKind.Claude, false) => ClaudeModes,
        (_, true) => WorktreeModes,
        _ => Modes
    };

    private PlanningStyle ComposerPlanning => Chat?.Session.Options.Planning ?? Project?.DraftPlanning ?? PlanningStyle.None;

    private void SelectPlanning(PlanningStyle style)
    {
        if (Project is null || Chat is { CanCompose: false } || ComposerMode == PermissionMode.Plan && ComposerPlanning == style)
            return;

        RunAsync(() => SaveComposerSelectionAsync(ComposerProfile, PermissionMode.Plan, style));
    }

    private void BindComposer()
    {
        BindDraftWorktree(ActiveChatPane, () => Chat);
        AutomationProperties.SetName(ProviderPicker, UiText.Get("SelectProvider"));
        AutomationProperties.SetName(ModelPicker, UiText.Get("ChooseModel"));
        ProviderPicker.ItemTemplate = ChatPaneView.ProviderTemplate;
        ComposerMenu.Bind(ProviderPicker, () => ComposerMenu.Providers(ProviderPicker, () => OpenSettings(SettingsCategory.Providers)));
        ComposerMenu.Bind(ModePicker, () => ComposerMenu.Modes(ModePicker, ChangeMode, (ComposerPlanning, SelectPlanning)));
        ModePicker.ItemTemplate = new FuncDataTemplate<PermissionMode>((mode, _) =>
        {
            var geometry = ChatPaneView.ModeIcon(mode);
            var glyph = new LineIcon { Data = geometry, Width = 14, Height = 14 };
            var text = Typography.Text(UiText.Get("Mode" + mode), "small");
            text.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { glyph, text } };
            var description = UiText.Get("ModeHint" + mode);
            ToolTip.SetTip(row, description);
            return row;
        });
        LineIcon.Label(ForceStopButton, UiText.Get("ForceStop"));
        LineIcon.Label(AttachButton, UiText.Get("AttachFiles"));
        LineIcon.Label(ComposerOptionsButton, UiText.Get("ComposerOptions"));
        LineIcon.Label(RemovePreparedContext, UiText.Get("RemovePreparedContext"));
        RemovePreparedContext.Click += (_, _) =>
        {
            if (Chat is { } chat)
            {
                RunAsync(() => chat.SetPendingContextAsync(null, _lifetime.Token));
            }
        };
        ComposerSettingsItem.Header = UiText.Get("ConfigureProvider");
        RefreshModelsItem.Header = UiText.Get("RefreshModels");
        ManualModelItem.Header = UiText.Get("ManualModel");
        ComposerSettingsItem.Click += (_, _) => OpenSettings(SettingsCategory.Providers);
        RefreshModelsItem.Click += (_, _) => RunAsync(RefreshModelsAsync);
        ManualModelItem.Click += (_, _) => RunAsync(EditModelAsync);
        AttachButton.Click += (_, _) => RunAsync(PickAttachmentsAsync);
        ManualModelInput.PlaceholderText = UiText.Get("ChooseModel");
        LineIcon.Label(SaveManualModelButton, UiText.Get("Save"));
        LineIcon.Label(CloseManualModelButton, UiText.Get("CancelAction"));
        CloseManualModelButton.Click += (_, _) => CloseManualModel();
        SaveManualModelButton.Click += (_, _) => RunAsync(SaveManualModelAsync);
        ManualModelInput.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                RunAsync(SaveManualModelAsync);
                args.Handled = true;
            }
            else if (args.Key == Key.Escape)
            {
                CloseManualModel();
                args.Handled = true;
            }
        };
        ProviderPicker.SelectionChanged += (_, _) =>
        {
            var index = ProviderPicker.SelectedIndex;
            if (!_rendering && !_working && index >= 0 && index < _shownProfiles.Count)
            {
                var profile = _workspace.LastChoice(_shownProfiles[index]);
                var mode = ComposerMode;
                if (mode == PermissionMode.BypassPermissions || mode == PermissionMode.Auto && profile.Kind != BackendKind.Claude)
                {
                    mode = PermissionMode.Manual;
                }

                RunAsync(() => SaveComposerSelectionAsync(profile, mode));
            }
        };
        ModelPicker.Click += (_, _) =>
        {
            var profile = ComposerProfile;
            var scope = ComposerScope;
            var catalog = _modelCatalogs.GetValueOrDefault(CatalogKey(profile));
            if (catalog == null)
            {
                _ = ReadModelsOnceAsync(profile, reportErrors: true);
            }
            var picker = new ModelPopover(profile, catalog, _shownModels);
            picker.Show(ModelPicker, choice =>
            {
                if (scope == ComposerScope && choice != profile && !_closing)
                {
                    RunAsync(() => SaveComposerSelectionAsync(choice, ComposerMode));
                }
            });
        };
        PromptInput.TextChanged += (_, _) =>
        {
            UpdateSendAvailability();
            if (!_rendering)
            {
                RememberDraft(_shownComposer, PromptInput.Text);
                ScheduleDraftSave();
                _ = RefreshSuggestionsAsync();
            }
        };
        BindComposerDrop(ActiveChatPane, AttachAsync);
    }

    private void BindComposerDrop(ChatPaneView pane, Func<IReadOnlyList<IStorageItem>, Task> attach)
    {
        var composer = pane.ComposerCard;
        DragDrop.SetAllowDrop(composer, true);
        composer.AddHandler(DragDrop.DragEnterEvent, (_, args) =>
            composer.Classes.Set("drop-target", pane.PromptInput.IsEnabled && args.DataTransfer.Contains(DataFormat.File)));
        composer.AddHandler(DragDrop.DragLeaveEvent, (_, _) => composer.Classes.Set("drop-target", false));
        composer.AddHandler(DragDrop.DragOverEvent, (_, args) =>
        {
            if (pane.PromptInput.IsEnabled && args.DataTransfer.Contains(DataFormat.File))
            {
                args.DragEffects = DragDropEffects.Copy;
                args.Handled = true;
            }
        });
        composer.AddHandler(DragDrop.DropEvent, (_, args) =>
        {
            composer.Classes.Set("drop-target", false);
            if (pane.PromptInput.IsEnabled && args.DataTransfer.TryGetFiles() is { Length: > 0 } files)
            {
                args.Handled = true;
                RunAsync(() => attach(files));
            }
        });
    }

    private void RenderComposer(WorkspaceProject? project, ProjectChat? chat)
    {
        var scope = ComposerScope;
        if (_shownComposer != scope || !ReferenceEquals(chat, _shownChat))
        {
            ManualModelPanel.IsVisible = false;
            HideComposerSuggestions();
            RememberDraft(_shownComposer, PromptInput.Text);
            _shownComposer = scope;
            _shownChat = chat;
            PromptInput.Text = chat?.Draft ?? (scope.Session is { } id
                ? _drafts.GetValueOrDefault(id)
                : _emptyDrafts.GetValueOrDefault(scope.Root, project?.Draft));
        }

        var profile = ComposerProfile;
        var list = _workspace.ProfilesFor(project).ToList();
        if (!list.Any(item => item.SameAccount(profile)))
        {
            list.Insert(0, profile);
        }

        if (!_shownProfiles.SequenceEqual(list))
        {
            _shownProfiles = list;
            ProviderPicker.ItemsSource = list;
        }

        ProviderPicker.SelectedIndex = list.FindIndex(item => item.SameAccount(profile));
        var hasCatalog = _modelCatalogs.TryGetValue(CatalogKey(profile), out var catalog);
        var label = UiText.Get(profile.Kind == BackendKind.OpenAi ? "ChooseModel" : "DefaultModel");
        var models = new List<BackendModel> { new(string.Empty, label, null) };
        if (hasCatalog && catalog is not null)
        {
            models.AddRange(catalog.Models);
        }

        if (profile.Model is { } model && !models.Any(item => item.Id == model))
        {
            models.Add(new BackendModel(model, model, null));
        }

        if (!_shownModels.SequenceEqual(models))
        {
            _shownModels = models.ToArray();
        }

        var selected = models.FirstOrDefault(item => item.Id == (profile.Model ?? string.Empty));
        var supportsEffort = ModelChoice.Levels(profile, catalog).Count > 0;
        ActiveChatPane.ShowModel(profile, selected?.DisplayName ?? label, supportsEffort);
        var modes = ComposerModes(profile.Kind, chat?.WorktreeAvailable == true, project?.IsMultiFolder == true);
        if (!ReferenceEquals(_shownModes, modes))
        {
            _shownModes = modes;
            ModePicker.ItemsSource = modes;
        }

        ModePicker.SelectedIndex = Math.Max(0, Array.IndexOf(modes, ComposerMode));
        var planning = ComposerMode == PermissionMode.Plan ? ComposerPlanning : PlanningStyle.None;
        ActiveChatPane.ShowPlanning(planning);
        ModePicker.Classes.Set("plan", ComposerMode == PermissionMode.Plan);
        ModePicker.Classes.Set("auto", ComposerMode is PermissionMode.AcceptEdits or PermissionMode.Auto);
        ModePicker.Classes.Set("bypass", ComposerMode is PermissionMode.BypassPermissions or PermissionMode.DontAsk);
        var editable = !_busyVisible && project is not null && !IsOpeningChat && chat?.CanCompose != false;
        ProviderPicker.IsEnabled = editable;
        ModelPicker.IsEnabled = editable;
        ModePicker.IsEnabled = editable;
        AttachButton.IsEnabled = editable;
        PromptInput.IsEnabled = editable;
        var delegating = chat is not null && _delegationRuns.ContainsKey(chat.Session.Id);
        UpdateSendAvailability();
        var sendState = delegating ? "SendWorking" : chat?.IsRunning == true ? "SendQueue" : "SendNow";
        LineIcon.Label(SendButton, UiText.Get(sendState));
        SendButton.Classes.Set("queue", chat?.IsRunning == true && !delegating);
        SendIcon.Data = chat?.IsRunning == true && !delegating ? IconGeometry.Queue : IconGeometry.Send;
        CancelTurnButton.IsVisible = chat?.IsRunning == true;
        ForceStopButton.IsVisible = chat?.IsRunning == true;
        var stopLabel = chat is { QueuedCount: > 0 }
            ? UiText.Format("CancelQueued", chat.QueuedCount) : UiText.Get("StopShort");
        LineIcon.Label(CancelTurnButton, stopLabel);
        CancelTurnLabel.Text = stopLabel;
        var context = chat?.Session.PendingContext;
        PreparedContextBar.IsVisible = context is { Length: > 0 };
        PreparedContextLabel.Text = context is null ? null : UiText.Format("PreparedContext", (context.Length + 3) / 4);
        RemovePreparedContext.IsEnabled = editable && chat?.IsRunning == false;
        RenderUsageStatus(chat?.Transcript.Usage);
        RenderAttachments();
    }

    private void UpdateSendAvailability()
    {
        var chat = Chat;
        var delegating = chat is not null && _delegationRuns.ContainsKey(chat.Session.Id);
        SendButton.IsEnabled = !_busyVisible && !IsOpeningChat && Project is not null && chat?.CanCompose != false && !delegating &&
            (!string.IsNullOrWhiteSpace(PromptInput.Text) || ComposerAttachments.Count > 0);
    }

    private async Task SaveComposerSelectionAsync(BackendProfile profile, PermissionMode mode, PlanningStyle? planning = null)
    {
        if (Project is not { } project)
        {
            return;
        }

        mode = ProjectFolderAccess.NormalizeMode(profile.Kind, project.IsMultiFolder, mode);
        if (Chat is { } chat)
        {
            if (!chat.CanSend)
                return;
            var id = chat.Session.Id;
            chat.SetSelection(profile, mode);
            var selection = chat.Session;
            await UpdateProjectAsync(project.Root, value => value with
            {
                Sessions = value.Sessions.Select(session => session.Id == id
                    ? session with
                    {
                        NextProfile = profile, NextMode = mode, SelectionRevision = selection.SelectionRevision,
                        Options = planning is { } style ? session.Options with { Planning = style } : session.Options,
                        DraftWorktree = session.DraftWorktree.HasValue && !ChatPersistence.CanUseWorktree(profile.Kind)
                            ? false : session.DraftWorktree
                    } : session).ToArray()
            });
            if (planning is { } selected)
            {
                var updated = chat.Session.Options with { Planning = selected };
                chat.SetOptions(updated);
            }
            if (!ChatPersistence.CanUseWorktree(profile.Kind))
            {
                chat.SetDraftWorktree(false);
            }
        }
        else
        {
            await UpdateProjectAsync(project.Root, value => value with
            {
                DraftProfile = profile, DraftMode = mode, DraftPlanning = planning ?? value.DraftPlanning
            });
        }

        await RememberModelAsync(profile);
        _ = EnsureComposerDataAsync();
    }

    private async Task RememberModelAsync(BackendProfile profile)
    {
        if (_workspace.LastChoice(profile) == profile && _workspace.LastModels.ContainsKey(ModelChoice.Key(profile)))
        {
            return;
        }
        var updated = await _store.UpdateAsync(state => state.Remember(profile), _lifetime.Token);
        _workspace = updated with { SelectedProject = _workspace.SelectedProject };
    }

    private async Task<SavedSession> SaveApprovedModeAsync(ProjectChat chat, ApprovedModeChange change)
    {
        var id = change.Expected.Id;
        await UpdateProjectAsync(chat.Root, project =>
        {
            var current = project.Sessions.FirstOrDefault(session => session.Id == id);
            if (current is null || !change.MatchesRuntime(current))
                throw ChatOwnershipLost();
            var sessions = project.Sessions.Select(session => session.Id == id ? change.Apply(session, change.MatchesSelection(chat.Session)) : session).ToArray();
            return project with { Sessions = sessions };
        });
        var saved = _workspace.Find(chat.Root)?.Sessions.FirstOrDefault(session => session.Id == id);
        return saved is not null && change.MatchesRuntime(saved) ? saved : throw ChatOwnershipLost();
    }

    private ChatOptions DefaultOptions(Configuration.ProjectConfiguration configuration) =>
        _workspace.DefaultPreset is { } name && _workspace.ChatPresets.TryGetValue(name, out var preset)
            ? preset : NewChatOptions(configuration);

    private async Task<ProjectChat> OpenDraftCoreAsync(WorkspaceProject project,
        (BackendProfile Profile, PermissionMode Mode, string Prompt) draft, (RolePreset? Role, WorktreeStart? Start, SavedSession? Pending) request)
    {
        var (role, start, pending) = request;
        if (pending is not null && _chats.Find(pending.Id)?.AutoApprovalRevocationPending == true)
            throw new AgentBackendException("chat_auto_approval_save_failed", UiText.Get("ChatAutoApproveSaveFailed"));
        var token = _lifetime.Token;
        var configuration = await _configurations.LoadAsync(project.Root, token);
        var persistence = new ChatPersistence(project.Root, _locks, _worktrees);
        var isolation = (configuration.Skills, UseWorktree: pending?.DraftWorktree == true, ScopedLease: true);
        var saved = start is null
            ? await persistence.CreateAsync(draft.Profile, token, isolation)
            : await persistence.CreateWorktreeAsync(draft.Profile, (configuration.Skills, start), token);
        var options = pending?.Options ?? DefaultOptions(configuration);
        if (pending is null && draft.Mode == PermissionMode.Plan)
            options = options with { Planning = project.DraftPlanning };
        saved = saved with
        {
            Mode = draft.Mode, Draft = draft.Prompt, Options = options,
            PendingAutoSkills = pending?.PendingAutoSkills ?? AutoSkillQueue.FromOptions(options),
            PendingContext = pending?.PendingContext,
            ChatAutoApprove = pending?.ChatAutoApprove == true, ChatAutoApproveAllOrdinary = pending?.ChatAutoApproveAllOrdinary, ChatAutoApproveMcp = pending?.ChatAutoApproveMcp == true,
            ChatAutoApproveRevision = pending?.ChatAutoApproveRevision ?? Guid.Empty,
            Title = role is null ? null : RoleLabel(role), Role = role?.Name, RolePreset = role
        };
        var selected = (project.Root, saved, configuration);
        ProjectChat? chat = null;
        try
        {
            chat = await ReadChatAsync(selected, token);
            var updated = await _store.UpdateAsync(state =>
            {
                var current = state.Find(project.Root) ?? throw ChatOwnershipLost();
                if (pending is not null && !current.Sessions.Any(item => item.Id == pending.Id &&
                    item.DraftWorktree == pending.DraftWorktree && item.IsOpen &&
                    item.ChatAutoApprove == pending.ChatAutoApprove && item.ChatAutoApproveAllOrdinary == pending.ChatAutoApproveAllOrdinary && item.ChatAutoApproveMcp == pending.ChatAutoApproveMcp &&
                    item.ChatAutoApproveRevision == pending.ChatAutoApproveRevision))
                {
                    throw ChatOwnershipLost();
                }

                SavedSession[] sessions = pending is null ? [.. current.Sessions, saved]
                    : current.Sessions.Select(item => item.Id == pending.Id ? saved : item).ToArray();
                return state.Put(current with { Sessions = sessions, SelectedSession = saved.Id, Draft = null })
                    with { SelectedProject = project.Root };
            }, token);
            var previous = Project?.SelectedSession;
            _workspace = updated;
            PreservePaneSelection(previous, saved.Id);
        }
        catch
        {
            if (chat is not null)
            {
                await chat.DisposeAsync();
            }
            await persistence.DiscardCreatedAsync(saved);
            throw;
        }

        if (pending is not null && _chats.Remove(pending.Id) is { } retired)
        {
            await RetireChatAsync(retired);
        }

        _chats.Add(chat);
        chat.Changed += OnChatChanged;
        RenderChat();
        if (pending is not null)
        {
            _drafts.Remove(pending.Id);
            _paneOffsets.Remove(pending.Id);
        }

        return chat;
    }

    private ChatOptions NewChatOptions(Configuration.ProjectConfiguration configuration)
    {
        var defaults = _workspace.DefaultsFor(Project);
        var skills = configuration.Skills.Skills.Select(skill => skill.Name).ToHashSet(StringComparer.Ordinal);
        var invocations = defaults.AutoSkills.Where(skill => skills.Contains(AutoSkillQueue.SkillName(skill))).ToArray();
        return defaults with { AutoSkills = invocations };
    }

    private async Task PersistChatAsync(string root, SavedSession saved, CancellationToken token)
    {
        var updated = await _store.UpdateAsync(state =>
        {
            var project = state.Find(root) ?? throw ChatOwnershipLost();
            var previous = project.Sessions.FirstOrDefault(session => session.Id == saved.Id)
                ?? throw ChatOwnershipLost();
            if (previous.ActiveRuntime != saved.ActiveRuntime &&
                (saved.PreviousRuntimes.Count == 0 || saved.PreviousRuntimes[^1] != previous.ActiveRuntime))
            {
                throw ChatOwnershipLost();
            }

            var sessions = project.Sessions.Select(session => session.Id == saved.Id
                ? saved with
                {
                    Draft = session.Draft, Title = session.Title, NextMode = session.NextMode, NextProfile = session.NextProfile, SelectionRevision = session.SelectionRevision,
                    Options = session.Options, AutoMerge = session.AutoMerge, IsOpen = session.IsOpen,
                    ChatAutoApprove = session.ChatAutoApprove, ChatAutoApproveAllOrdinary = session.ChatAutoApproveAllOrdinary, ChatAutoApproveMcp = session.ChatAutoApproveMcp,
                    ChatAutoApproveRevision = session.ChatAutoApproveRevision,
                    PendingAutoSkills = session.PendingAutoSkills ?? saved.PendingAutoSkills
                }
                : session).ToArray();
            return state.Put(project with { Sessions = sessions });
        }, token);
        _workspace = updated with { SelectedProject = _workspace.SelectedProject };
    }

    private async Task<IReadOnlyList<QueuedAutoSkill>> PersistAutoSkillConsumptionAsync(ProjectChat chat,
        IReadOnlySet<Guid> delivered, CancellationToken token)
    {
        var id = chat.Session.Id;
        var updated = await _store.UpdateAsync(state =>
        {
            var project = state.Find(chat.Root) ?? throw ChatOwnershipLost();
            var selected = project.Sessions.FirstOrDefault(session => session.Id == id) ?? throw ChatOwnershipLost();
            if (selected.ActiveRuntime != chat.Session.ActiveRuntime)
            {
                throw ChatOwnershipLost();
            }

            var pending = AutoSkillQueue.RemoveDelivered(selected.PendingAutoSkills, delivered);
            var sessions = project.Sessions.Select(session => session.Id == id ? session with { PendingAutoSkills = pending } : session).ToArray();
            return state.Put(project with { Sessions = sessions });
        }, token);
        _workspace = updated with { SelectedProject = _workspace.SelectedProject };
        return _workspace.Find(chat.Root)?.Sessions.FirstOrDefault(session => session.Id == id)?.PendingAutoSkills ?? [];
    }

    private static AgentBackendException ChatOwnershipLost() =>
        new("desktop_chat_ownership_lost", "The chat has moved to another owner.");

    private async Task RefreshModelsAsync()
    {
        var profile = ComposerProfile;
        await ReadComposerModelsAsync(profile, reportErrors: true);
        if (Chat is { } chat && SupportsPlanLimits(profile))
        {
            await RefreshLimitsInBackgroundAsync(chat);
        }
    }

    private async Task ReadComposerModelsAsync(BackendProfile profile, bool reportErrors)
    {
        if (Project is not { } project)
        {
            return;
        }

        var cwd = Chat?.WorkingDirectory ?? project.Root;
        var key = CatalogKey(profile);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var models = await _backend.ReadModelsAsync(profile, cwd, timeout.Token);
            _modelCatalogs[key] = models;
            if (!_closing && CatalogKey(ComposerProfile) == key)
            {
                RenderChat();
            }
        }
        catch (Exception error) when (error is IOException or HttpRequestException or AgentBackendException or
            System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or OperationCanceledException)
        {
            Trace.TraceWarning($"Parley Desktop model catalog failed: {error.Message}");
            if (reportErrors && !_closing && CatalogKey(ComposerProfile) == key)
            {
                WorkspaceError.Text = UiText.Get("ModelCatalogUnavailable");
                WorkspaceError.IsVisible = true;
            }
        }
    }

    internal static ModelCatalogKey CatalogKey(BackendProfile profile) => (profile.Kind, profile.Id, profile.Endpoint,
        profile.Executable, profile.ConfigDirectory, profile.ClaudeAuthentication, profile.ClaudeConnection, profile.SecretReference);

    private static bool SupportsPlanLimits(BackendProfile profile) => profile.Kind is BackendKind.Claude or BackendKind.Codex;

    private async Task EnsureComposerDataAsync()
    {
        if (_closing || Project is null)
        {
            return;
        }

        var profile = ComposerProfile;
        var chat = Chat;
        ApplyCachedLimits();

        var models = _modelCatalogs.ContainsKey(CatalogKey(profile))
            ? Task.CompletedTask
            : ReadModelsOnceAsync(profile, reportErrors: false);
        var limits = !SupportsPlanLimits(profile) || _planLimits.IsFresh(profile, DateTimeOffset.UtcNow)
            ? Task.CompletedTask
            : chat is null ? PrefetchLimitsAsync(profile) : RefreshLimitsInBackgroundAsync(chat);
        await Task.WhenAll(models, limits);
    }

    private void ApplyCachedLimits()
    {
        if (_closing || Chat is not { } chat || chat.Transcript.Usage.Limits is not null ||
            _planLimits.Find(ComposerProfile) is not { } cached)
        {
            return;
        }

        chat.Transcript.Usage.Limits = cached;
        RenderUsageStatus(chat.Transcript.Usage);
    }

    private async Task PrefetchLimitsAsync(BackendProfile profile)
    {
        if (_limitsRefreshing || Project is not { } project)
        {
            return;
        }

        _limitsRefreshing = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var limits = await _backend.ReadLimitsAsync(profile, project.Root, timeout.Token);
            _planLimits.Remember(profile, limits, DateTimeOffset.UtcNow);
            ApplyCachedLimits();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Parley Desktop limits prefetch failed: {error.Message}");
        }
        finally
        {
            _limitsRefreshing = false;
        }
    }

    private async Task RefreshLimitsInBackgroundAsync(ProjectChat chat)
    {
        if (_limitsRefreshing)
        {
            return;
        }

        _limitsRefreshing = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            await RefreshPlanLimitsAsync(chat, timeout.Token);
            ApplyCachedLimits();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Parley Desktop limits refresh failed: {error.Message}");
        }
        finally
        {
            _limitsRefreshing = false;
        }
    }

    private async Task ReadModelsOnceAsync(BackendProfile profile, bool reportErrors)
    {
        var key = CatalogKey(profile);
        if (!_modelLoads.Add(key))
        {
            return;
        }

        try
        {
            await ReadComposerModelsAsync(profile, reportErrors);
        }
        finally
        {
            _modelLoads.Remove(key);
        }
    }

    private Task EditModelAsync()
    {
        ManualModelInput.Text = ComposerProfile.Model;
        ManualModelPanel.IsVisible = true;
        ManualModelInput.Focus();
        return Task.CompletedTask;
    }

    private async Task SaveManualModelAsync()
    {
        var text = ManualModelInput.Text?.Trim();
        var profile = ComposerProfile;
        var key = CatalogKey(profile);
        var catalog = _modelCatalogs.GetValueOrDefault(key);
        var model = string.IsNullOrWhiteSpace(text) ? null : text;
        var selected = ModelChoice.SelectModel(profile, model, catalog);
        await SaveComposerSelectionAsync(selected, ComposerMode);
        CloseManualModel();
    }

    private void CloseManualModel()
    {
        ManualModelPanel.IsVisible = false;
        PromptInput.Focus();
    }

    private async Task RefreshSuggestionsAsync()
    {
        HideComposerSuggestions();
        if (Project is not { } project || Chat?.Approval is not null || PromptInput.Text is not { Length: > 0 } text)
        {
            return;
        }

        var caret = Math.Clamp(PromptInput.CaretOffset, 0, text.Length);
        var start = caret;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
        {
            start--;
        }

        var word = text[start..caret];
        if (word.Length == 0 || word[0] is not ('@' or '/'))
        {
            return;
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _suggestionsCancellation = cancellation;
        try
        {
            var token = cancellation.Token;
            IEnumerable<(string Value, string? Description)> entries;
            if (word[0] == '@')
            {
                var fragment = word[1..];
                var slash = fragment.LastIndexOf('/');
                var directory = slash < 0 ? string.Empty : fragment[..slash];
                var filter = fragment[(slash + 1)..];
                var files = new ProjectFiles(Chat?.WorkingDirectory ?? project.Root, project.Folders);
                var children = await files.ListAsync(directory, token);
                entries = children.Where(file => file.Name.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
                    .Select(file => ("@" + file.RelativePath.Replace('\\', '/') + (file.IsDirectory ? "/" : string.Empty), (string?)null));
            }
            else
            {
                var configuration = Chat?.Configuration ?? await _configurations.LoadAsync(project.Root, token);
                var disabled = Chat?.Session.Options.DisabledSkills ?? [];
                var commands = configuration.Skills.Skills.Where(skill => !disabled.Contains(skill.Name, StringComparer.Ordinal))
                    .Select(skill => (Value: "/" + skill.Name, Description: (string?)skill.Description))
                    .Prepend((Value: "/clear", Description: (string?)UiText.Get("ClearCommandDescription")));
                if (ComposerProfile.Kind == BackendKind.Claude)
                {
                    var disabledClaude = Chat?.Session.Options.DisabledClaudeSkills ?? [];
                    var claude = configuration.ClaudeSkills.Where(skill => !disabledClaude.Contains(skill.Name, StringComparer.Ordinal))
                        .Select(skill => (Value: "/" + skill.Name, Description: (string?)skill.Description));
                    commands = commands.Concat(claude).DistinctBy(command => command.Value, StringComparer.Ordinal);
                }
                if (ComposerProfile.Kind == BackendKind.OpenAi)
                {
                    commands = commands.Prepend((Value: "/compact", Description: (string?)UiText.Get("CompactCommandDescription")));
                }

                entries = commands.Where(command => command.Value.StartsWith(word, StringComparison.OrdinalIgnoreCase));
            }

            token.ThrowIfCancellationRequested();
            if (PromptInput.Text != text || PromptInput.CaretOffset != caret)
            {
                return;
            }

            ComposerSuggestions.Children.Clear();
            foreach (var suggestion in entries.Take(8))
            {
                var title = new TextBlock { Text = suggestion.Value, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = Avalonia.Media.FontWeight.Medium };
                var glyph = new LineIcon
                {
                    Data = suggestion.Value.StartsWith('/') ? IconGeometry.Command : suggestion.Value.EndsWith('/') ? IconGeometry.Folder : IconGeometry.FileText,
                    Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Top, Margin = new Avalonia.Thickness(0, 2, 0, 0)
                };
                glyph.Classes.Add("muted");
                var content = new StackPanel { Spacing = 1, Children = { title } };
                if (!string.IsNullOrWhiteSpace(suggestion.Description))
                {
                    var description = new TextBlock { Text = suggestion.Description, TextTrimming = TextTrimming.CharacterEllipsis };
                    description.Classes.Add("small");
                    description.Classes.Add("muted");
                    content.Children.Add(description);
                }

                Grid.SetColumn(content, 1);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, Children = { glyph, content } };
                var button = new Button { Content = row, Focusable = false };
                button.Classes.Add("suggestion");
                button.Click += (_, _) =>
                {
                    if (PromptInput.Text != text)
                    {
                        HideComposerSuggestions();
                        return;
                    }

                    var suffix = suggestion.Value.EndsWith('/') ? string.Empty : " ";
                    PromptInput.Text = text[..start] + suggestion.Value + suffix + text[caret..];
                    PromptInput.CaretOffset = start + suggestion.Value.Length + suffix.Length;
                    PromptInput.Focus();
                    _ = RefreshSuggestionsAsync();
                };
                ComposerSuggestions.Children.Add(button);
            }

            ComposerSuggestionsPanel.IsVisible = ComposerSuggestions.Children.Count > 0;
        }
        catch (Exception error) when (error is IOException or ArgumentException or OperationCanceledException or UnauthorizedAccessException)
        {
        }
        finally
        {
            if (ReferenceEquals(_suggestionsCancellation, cancellation))
            {
                _suggestionsCancellation = null;
            }
        }
    }

    private void HideComposerSuggestions()
    {
        _suggestionsCancellation?.Cancel();
        _highlightedSuggestion = -1;
        ComposerSuggestionsPanel.IsVisible = false;
    }

    private bool HandleComposerSuggestion(KeyEventArgs args)
    {
        var suggestions = ComposerSuggestions.Children;
        if (!PromptInput.IsKeyboardFocusWithin || !ComposerSuggestionsPanel.IsVisible || suggestions.Count == 0 ||
            args.KeyModifiers != KeyModifiers.None)
        {
            return false;
        }

        switch (args.Key)
        {
            case Key.Escape:
                HideComposerSuggestions();
                return true;
            case Key.Tab when suggestions.Count > 0:
                var target = _highlightedSuggestion >= 0 ? _highlightedSuggestion : 0;
                suggestions[target].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return true;
            case Key.Enter when _highlightedSuggestion >= 0:
                suggestions[_highlightedSuggestion].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return true;
            case Key.Down:
            case Key.Up:
                if (_highlightedSuggestion >= 0)
                {
                    suggestions[_highlightedSuggestion].Classes.Remove("selected");
                }

                var direction = args.Key == Key.Down ? 1 : -1;
                var current = _highlightedSuggestion < 0 && direction < 0 ? 0 : _highlightedSuggestion;
                _highlightedSuggestion = (current + suggestions.Count + direction) % suggestions.Count;
                var selected = suggestions[_highlightedSuggestion];
                selected.Classes.Add("selected");
                selected.BringIntoView();
                return true;
            default:
                return false;
        }
    }

    private async Task PickAttachmentsAsync()
    {
        var picker = new FilePickerOpenOptions { Title = UiText.Get("AttachFiles"), AllowMultiple = true };
        var files = await StorageProvider.OpenFilePickerAsync(picker);
        await AttachAsync(files);
    }

    private async Task AttachAsync(IReadOnlyList<IStorageItem> files)
    {
        var scope = ComposerScope;
        if (!_attachments.TryGetValue(scope, out var attachments))
        {
            attachments = [];
            _attachments.Add(scope, attachments);
        }

        for (var index = 0; index < files.Count && attachments.Count < 8; index++)
        {
            var file = files[index];
            if (file.TryGetLocalPath() is not { } path)
            {
                continue;
            }

            try
            {
                path = RegularPath.Check(path, directory: false);
                var extension = Path.GetExtension(path).ToLowerInvariant();
                var mime = extension switch
                {
                    ".png" => "image/png",
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".webp" => "image/webp",
                    ".gif" => "image/gif",
                    _ => null
                };
                var input = await RegularFileRead.ReadAsync(path, mime is null ? 64_000 : 4_000_000, _lifetime.Token);
                if (input is null)
                {
                    throw new IOException();
                }

                var name = Path.GetFileName(path);
                if (mime is null)
                {
                    var encoding = new UTF8Encoding(false, true);
                    var value = encoding.GetString(input);
                    attachments.Add(new ChatAttachment(name, value, null));
                }
                else
                {
                    var image = new TurnImage(mime, input);
                    var thumbnail = await Task.Run(() => AttachmentPreview.Encode(input), _lifetime.Token);
                    attachments.Add(new ChatAttachment(name, null, image) { Thumbnail = thumbnail });
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                WorkspaceError.Text = UiText.Get("AttachmentReadFailed");
                WorkspaceError.IsVisible = true;
            }
        }
    }

    private void RenderAttachments()
    {
        UpdateSendAvailability();
        var scope = ComposerScope;
        var attachments = ComposerAttachments;
        if (_shownAttachmentScope == scope && _shownAttachments.SequenceEqual(attachments))
        {
            return;
        }

        _shownAttachments = attachments.ToArray();
        _shownAttachmentScope = scope;
        RenderAttachmentList(AttachmentList, attachments, attachment => RemoveAttachment(scope, attachment));
    }

    private void RemoveAttachment((string Root, Guid? Session) scope, ChatAttachment attachment)
    {
        if (_attachments.TryGetValue(scope, out var current))
        {
            current.Remove(attachment);
            RenderAttachments();
            if (scope.Session is { } id && _chats.Find(id) is { } chat)
            {
                RefreshSplit(chat);
            }
        }
    }

    private static void RenderAttachmentList(WrapPanel list, IReadOnlyList<ChatAttachment> attachments, Action<ChatAttachment> remove)
    {
        list.Children.Clear();
        list.IsVisible = attachments.Count > 0;
        for (var index = 0; index < attachments.Count; index++)
        {
            var attachment = attachments[index];
            var text = new TextBlock { Text = attachment.Name, MaxWidth = 180, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            text.Classes.Add("path");
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
            var preview = new AttachmentPreview(attachment.Name, attachment.Thumbnail);
            if (preview.CreateImage(20) is { } image)
            {
                content.Children.Add(image);
            }

            if (attachment.Image is not null)
            {
                var badge = new Border { Child = new TextBlock { Text = "IMG" }, VerticalAlignment = VerticalAlignment.Center };
                badge.Classes.Add("image-badge");
                content.Children.Add(badge);
            }
            else
            {
                var fileIcon = new LineIcon { Data = IconGeometry.FileText, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
                fileIcon.Classes.Add("muted");
                content.Children.Add(fileIcon);
            }

            text.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(text);
            var bytes = attachment.Image?.Data.Length ?? Encoding.UTF8.GetByteCount(attachment.Text ?? string.Empty);
            var size = Typography.Text(bytes < 1024 ? $"{bytes} B" : $"{bytes / 1024d:0.#} KB", "caption");
            size.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(size);
            var button = LineIcon.CompactButton(IconGeometry.Close, UiText.Format("RemoveAttachment", attachment.Name));
            button.Width = 20;
            button.Height = 20;
            content.Children.Add(button);
            var chip = new Border { Child = content };
            chip.Classes.Add("chip");
            ToolTip.SetTip(chip, UiText.Format(attachment.Image is null ? "AttachmentTip" : "ImageAttachmentTip", attachment.Name));
            button.Click += (_, _) => remove(attachment);
            list.Children.Add(chip);
            Motion.ScaleIn(chip);
        }
    }

    private void RememberDraft((string Root, Guid? Session) scope, string? value)
    {
        if (scope.Session is { } id)
        {
            _drafts[id] = value ?? string.Empty;
            if (_chats.Find(id) is { } chat)
            {
                chat.Draft = value;
            }
        }
        else if (!string.IsNullOrEmpty(scope.Root))
        {
            _emptyDrafts[scope.Root] = value;
        }
    }

    private void RestoreComposerDraft(ProjectChat chat, ChatSubmission submission)
    {
        if (ReferenceEquals(chat, _shownChat) && _previewDirectory is not null &&
            submission.Prompt.StartsWith("/preview ", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var scope = (chat.Root, (Guid?)chat.Session.Id);
        var current = _drafts.TryGetValue(chat.Session.Id, out var saved) ? saved : chat.Draft;
        var draft = string.IsNullOrWhiteSpace(submission.Prompt) ? current :
            string.IsNullOrWhiteSpace(current) ? submission.Prompt : current + "\n\n" + submission.Prompt;
        RememberDraft(scope, draft);
        if (!_closing && submission.Attachments.Count > 0)
        {
            if (!_attachments.TryGetValue(scope, out var files))
            {
                files = [];
                _attachments.Add(scope, files);
            }

            files.AddRange(submission.Attachments);
        }

        if (!_closing && ReferenceEquals(chat, _shownChat))
        {
            PromptInput.Text = draft;
            RenderAttachments();
        }

        ScheduleDraftSave();
    }

    private Task SaveDraftsAsync()
    {
        var drafts = new Dictionary<Guid, string>(_drafts);
        var projectDrafts = new Dictionary<string, string?>(_emptyDrafts, WorkspacePaths.Comparer);
        return _store.UpdateAsync(state =>
        {
            var projects = state.Projects.Select(project => project with
            {
                Draft = projectDrafts.GetValueOrDefault(project.Root, project.Draft),
                Sessions = project.Sessions.Select(session => session with
                {
                    Draft = drafts.TryGetValue(session.Id, out var draft) ? draft : session.Draft
                }).ToArray()
            }).ToArray();
            return state with { Projects = projects };
        }, _lifetime.Token);
    }

    private void ScheduleDraftSave()
    {
        if (_closing)
        {
            return;
        }

        _draftSaveCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _draftSaveCancellation = cancellation;
        _draftSave = SaveDraftsAfterAsync(_draftSave, cancellation);
    }

    private async Task SaveDraftsAfterAsync(Task previous, CancellationTokenSource cancellation)
    {
        try
        {
            await previous;
            await Task.Delay(450, cancellation.Token);
            await SaveDraftsAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            WorkspaceError.Text = UiText.Get("WorkspaceFailure");
            WorkspaceError.IsVisible = true;
        }
        finally
        {
            if (ReferenceEquals(_draftSaveCancellation, cancellation))
            {
                _draftSaveCancellation = null;
            }

            cancellation.Dispose();
        }
    }
}
