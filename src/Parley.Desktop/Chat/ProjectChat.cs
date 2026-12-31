using System.Text.Json;
using Parley.Core;
using Parley.Core.Claude;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Configuration;
using Parley.Desktop.Chat.UnityDiagnostics;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed partial class ProjectChat : IAsyncDisposable
{

    private static readonly TurnExecutionOptions Execution = new()
    {
        Deadline = Timeout.InfiniteTimeSpan,
        ToolDeadline = TimeSpan.FromSeconds(30)
    };

    private readonly ChatPersistence _persistence;
    private readonly Lazy<ChatImageStore> _legacyImages = new(() =>
    {
        var directory = Directory.CreateTempSubdirectory("parley-image-history-");
        return new ChatImageStore(directory.FullName);
    });
    private readonly Func<BackendProfile, IAgentBackend> _backend;
    private readonly List<PendingApproval> _approvals = [];
    private readonly ProjectConfigurations _configurations;
    private readonly Dictionary<string, McpServerStatus> _mcpStatuses = new(StringComparer.Ordinal);
    internal MessageOutbox Outbox { get; } = new();
    internal ProposalReviewChain ProposalReview { get; } = new();
    internal DateTimeOffset StartedAt { get; private set; }
    private TurnInput? _input;
    private PendingMessage? _sending;
    private IReadOnlyList<AttachmentPreview> _sendingAttachments = [];
    private bool _receivedOutput;
    private readonly System.Collections.Concurrent.ConcurrentQueue<ChatDelegation> _delegation = new();
    private SessionAccess? _access;
    private SessionAccess Access => _access ?? throw new InvalidOperationException("The chat is still a draft.");
    private SessionAccess? _previewOwner;
    private AgentSession? _agent;
    private IDisposable? _folderUse;
    private bool _folderTurnActive, _folderUseUncertain;
    private int _disposingAgents;
    private Launch.ClaudeStreamFacts? _facts;
    private string? _launchFingerprint;
    private Task? _run;
    private Task? _pendingSend;
    private CancellationTokenSource? _turnCancellation;
    private bool _busy;
    private bool _ownershipLost;
    private ProjectStatus _status = ProjectStatus.Idle;
    private bool? _allowMcp;
    private int _mcpRevision;
    private int _loadedRuntimes;
    private string? _displayPrompt;
    private IReadOnlyList<AttachmentPreview> _displayAttachments = [];
    private bool _disposing;
    private ApprovedModeChange? _approvedMode;
    private PlanFollowUp _review = new();
    private bool _interruptionShown;
    private bool _delegatedExecution;
    private bool _leadExecution;
    private Lead.LeadPlanCapture? _leadSupervisor;
    private CancellationTokenSource? _leadSupervisorCancellation;
    internal SemaphoreSlim LeadOwnershipGate { get; } = new(1, 1);
    internal Action<Guid>? LeadGenerationChanged { get; set; }
    private TaskCompletionSource? _leadCompletion;
    private bool _awaitingDelegationReview;
    private TurnStatus _lastTurnStatus;
    private IReadOnlyList<BackgroundTask> _backgroundTasks = [];
    private CancellationToken _runToken;
    private (ToolsKey Key, McpHub? Mcp, SessionToolPolicy Policy, UnityDiagnosticTools? Diagnostics)? _tools;

    internal event Action<ProjectChat>? Changed;

    internal string Root { get; }
    internal string WorkingDirectory => _access?.Metadata.WorkingDirectory ?? Root;
    internal string? DraftBase { get; set; }
    internal bool IsDraft => Session.DraftWorktree.HasValue;
    internal bool HasWorktree => !IsDraft && ChatPersistence.HasWorktree(Access.Metadata);
    internal SessionWorktree Worktree => new(Session.Id, WorkingDirectory, Session.WorktreeBranch);
    internal TurnStatus LastTurnStatus => _lastTurnStatus;
    internal bool WorktreeAvailable { get; private set; }
    internal bool CanSend => IsWritable && !_retiredRuntimeCleanupUncertain && (!HasWorktree || WorktreeAvailable);
    internal bool CanCompose => CanSend && !_delegatedExecution && !_leadExecution && !_disposing;
    private volatile bool _autoApprovalSuspended;
    private (Guid Turn, string Call, string Tool)? _chatAutoApproved;
    internal bool AutoApproveEnabled => Session.HasCurrentAutoApprovalConsent && !_autoApprovalSuspended;
    internal bool AutoApprovalRevocationPending => Session.ChatAutoApprove && _autoApprovalSuspended;
    internal bool CanSetAutoApproval => CanSend && !_disposing && !Session.LeadReadOnly;
    internal bool LeadPinned { get; set; }
    internal Guid? LeadGeneration => IsDraft ? null : Access.ActiveLease?.Generation;
    internal bool PreventRetirement => LeadPinned || _leadExecution || RetiredRuntimeQuarantined;
    internal bool RetiredRuntimeQuarantined => _retiredRuntimeCleanupUncertain || _nativeProposalDiscardPaused && IsRunning;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ProjectChat> RetiredRuntimeQuarantine = new();
    internal static bool IsRuntimeQuarantined(Guid runtime) => RetiredRuntimeQuarantine.ContainsKey(runtime);
    private SavedSession _session = null!;
    internal SavedSession Session { get => Volatile.Read(ref _session); private set => Volatile.Write(ref _session, value); }
    internal RolePreset? Role => Session.RolePreset ?? RolePresetCatalog.BuiltIn(Session.Role);
    internal string? Draft { get; set; }
    internal ChatTranscript Transcript { get; private set; } = new();
    internal PendingApproval? Approval => _approvals.Count == 0 ? null : _approvals[0];
    internal bool IsRunning => _busy;
    internal bool IsWritable => IsDraft || Access.IsWritable && !_ownershipLost;
    internal bool CanTakeOver => !IsDraft && Access.ActiveLease is { } lease && lease.SessionId == Session.ActiveRuntime && !IsWritable;
    internal SessionLeaseInfo? BlockingLease => IsWritable ? null : Access.ActiveLease;
    private Guid? _awaitingRevisedPlan;
    private bool _nativeProposalDiscardPaused;
    private bool _retiredRuntimeCleanupUncertain;
    private NativeProposalRetirement? _nativeProposalRetirement;
    private Task<RetirementIntent>? _nativeDiscardIntent;
    private sealed record RetirementIntent(SessionAccess Owner, string? Marker, Exception? Failure);
    private sealed class NativeProposalRetirement
    {
        internal volatile bool Retiring;
        internal volatile bool Retired;
        internal bool Closed => Retiring || Retired;
    }
    private bool InteractivePlanReview => !_delegatedExecution && !_leadExecution && _leadSupervisor is null && !Session.LeadReadOnly;
    internal Guid? ResponseReviewTurn => InteractivePlanReview
        ? (Session is { Profile.Kind: BackendKind.OpenAi, Mode: PermissionMode.Plan } ? Transcript.ReviewableResponse : null) ?? _awaitingRevisedPlan ?? ProposalReview.RecoveryTurn
        : null;
    internal bool HasPendingResponseReview => ResponseReviewTurn is not null;
    internal bool HasActualResponseReview => HasResponseReview && Transcript.ReviewableResponse is { } review && review != _awaitingRevisedPlan &&
        Session is { Profile.Kind: BackendKind.OpenAi, Mode: PermissionMode.Plan };
    internal bool CanApproveResponseReview => HasActualResponseReview && !ProposalReview.BlocksFinalApproval;
    internal bool HasResponseReview => HasPendingResponseReview && !IsRunning && Approval is null && CanCompose && !Session.LeadReadOnly;
    internal ProjectStatus Status => Approval is not null || _awaitingDelegationReview || HasResponseReview ? ProjectStatus.NeedsInput
        : _status == ProjectStatus.Idle && HasBackgroundWork ? ProjectStatus.Running : _status;
    internal IReadOnlyList<BackgroundTask> BackgroundTasks => _backgroundTasks;
    internal bool HasBackgroundWork => _backgroundTasks.Count > 0;
    internal bool HasStarted => IsRunning || Transcript.Lines.Count > 0 || Transcript.BackendSessionId is not null;
    internal IReadOnlyList<ClaudeProjectSkill> EnabledClaudeSkills => Configuration.ClaudeSkills
        .Where(skill => !Session.Options.DisabledClaudeSkills.Contains(skill.Name, StringComparer.Ordinal)).ToArray();
    internal ProjectConfiguration Configuration { get; private set; }
    internal IReadOnlyDictionary<string, McpServerStatus> McpStatuses => _mcpStatuses;
    internal int QueuedCount => Outbox.Queued;
    internal Func<SavedSession, CancellationToken, Task>? Persist { get; set; }
    internal Func<IReadOnlySet<Guid>, CancellationToken, Task<IReadOnlyList<QueuedAutoSkill>>>? PersistAutoSkillConsumption { get; set; }
    internal Func<ApprovedModeChange, Task<SavedSession>>? PersistApprovedMode { get; set; }
    internal Action<ChatSubmission>? RestoreDraft { get; set; }
    internal Func<string?>? ReadProjectInstructions { get; set; }
    internal ProjectFolderAccess? ProjectFolders { get; init; }
    internal Func<IReadOnlyList<ToolAllowRule>>? ReadAllowRules { get; set; }
    internal Func<SavedSession, Func<IReadOnlyList<ToolAllowRule>, bool, bool, bool>,
        CancellationToken, Task<bool>>? VerifyAutoApproval { get; set; }
    internal Func<int>? ReadMaxDelegationHops { get; set; }
    internal Func<IReadOnlyList<string>>? ReadLaunchArguments { get; set; }
    internal Func<BackendProfile, Launch.ClaudeLaunch, IAgentBackend>? CreateLaunchedBackend { get; set; }
    internal Func<ProjectChat, IReadOnlyList<ChatDelegation>, CancellationToken, Task<DelegationReply?>>? RunDelegations { get; set; }

    internal ValueTask EnsureWritableAsync(CancellationToken token) =>
        IsDraft ? ValueTask.CompletedTask : Access.EnsureWritableAsync(token);

    internal void SetDraftWorktree(bool enabled)
    {
        if (IsDraft)
        {
            Session = Session with { DraftWorktree = enabled };
        }
    }

    internal ProjectChat(
        (string Root, SavedSession Session, ChatPersistence Persistence) project,
        SessionAccess? access,
        (Func<BackendProfile, IAgentBackend> Backend, ProjectConfigurations Service, ProjectConfiguration Configuration) runtime)
    {
        Root = project.Root;
        Session = project.Session.PendingAutoSkills is null
            ? project.Session with { PendingAutoSkills = AutoSkillQueue.FromOptions(project.Session.Options) }
            : project.Session;
        Draft = Session.Draft;
        _persistence = project.Persistence;
        if (IsDraft != (access is null))
        {
            throw new ArgumentException("Only a draft can be opened without session access.", nameof(access));
        }

        _access = access;
        _backend = runtime.Backend;
        _configurations = runtime.Service;
        Configuration = runtime.Configuration;
        Transcript.ModelLabel = Session.Profile.Model ?? Session.Profile.DisplayName;
    }

    internal void SuspendAutoApproval()
    {
        _autoApprovalSuspended = true;
        Changed?.Invoke(this);
    }

    internal void ApplyAutoApproval(SavedSession expected, bool enabled, Guid revision)
    {
        if (Session.Id != expected.Id || Session.ChatAutoApproveRevision != expected.ChatAutoApproveRevision ||
            !CanSetAutoApproval)
            return;
        Session = Session with { ChatAutoApprove = enabled, ChatAutoApproveAllOrdinary = enabled, ChatAutoApproveMcp = enabled, ChatAutoApproveRevision = revision };
        _autoApprovalSuspended = false;
        Changed?.Invoke(this);
    }

    internal void SetMcpConsent(bool allowed) => _allowMcp = allowed;

    internal void SetDelegationReview(bool pending)
    {
        if (_awaitingDelegationReview != pending)
        {
            _awaitingDelegationReview = pending;
            Changed?.Invoke(this);
        }
    }

    internal bool NeedsMcpConsent(PermissionMode mode) => _allowMcp is null &&
        Configuration.Servers.Any(server => !Session.Options.DisabledServers.Contains(server, StringComparer.Ordinal)) &&
        ProjectConfigurations.AllowsMcp(mode);

    internal void RefreshSkills(SkillCatalog skills, IReadOnlyList<ClaudeProjectSkill> claudeSkills)
    {
        Configuration = Configuration with { Skills = skills, ClaudeSkills = claudeSkills };
        Changed?.Invoke(this);
    }

    internal void RefreshConfiguration(ProjectConfiguration configuration)
    {
        var changed = Configuration.McpSnapshot?.Revision != configuration.McpSnapshot?.Revision;
        Configuration = configuration;
        if (changed)
        {
            _allowMcp = null;
            _mcpRevision++;
            _mcpStatuses.Clear();
        }

        Changed?.Invoke(this);
    }

    internal async Task<bool> RefreshWorktreeAsync(CancellationToken token)
    {
        if (!HasWorktree)
        {
            return false;
        }

        WorktreeAvailable = await _persistence.VerifyWorktreeAsync(Access.Metadata, token, (Session.Id, Session.WorktreeBranch));
        Changed?.Invoke(this);
        return WorktreeAvailable;
    }

    internal async Task RemoveWorktreeAsync(CancellationToken token)
    {
        if (IsRunning || !IsWritable || !HasWorktree)
        {
            return;
        }

        using var gate = _persistence.LockWorktree(Access.Metadata, Session.Id);
        await Access.EnsureWritableAsync(token);
        await DisposeAgentAsync();

        try
        {
            await _persistence.RemoveWorktreeAsync(Access.Metadata, token, (Session.Id, Session.WorktreeBranch));
        }
        finally
        {
            await RefreshWorktreeAsync(token);
        }
    }

    internal async Task RefreshHistoryAsync(CancellationToken token)
    {
        while (_loadedRuntimes < Session.PreviousRuntimes.Count)
        {
            var id = Session.PreviousRuntimes[_loadedRuntimes];
            await foreach (var entry in _persistence.ReadArchiveAsync(id, token))
            {
                await RestoreHistoryEntryAsync(entry, _persistence.Images(id), token);
            }

            Transcript.BeginRuntime();
            _loadedRuntimes++;
        }

        if (Session.RuntimeId is not null && _loadedRuntimes > 0 && Transcript.HistoryPosition == 0)
        {
            Transcript.Add("SpeakerNotice", Session.ToolsChanged
                ? UiText.Get("ToolsUpdated") : UiText.Format("ProviderSwitched", Session.Profile.DisplayName));
        }

        var entries = Access.ReadHistoryAsync(Transcript.HistoryPosition, token);
        var count = 0;
        await foreach (var entry in entries)
        {
            await RestoreHistoryEntryAsync(entry, _persistence.Images(Access.Metadata.Id), token);
            if (++count == 128)
            {
                Changed?.Invoke(this);
                await Task.Yield();
                count = 0;
            }
        }

        if (Transcript.HasIncompleteTurn && !_interruptionShown && !IsRunning)
        {
            _interruptionShown = true;
            Transcript.Add("SpeakerNotice", UiText.Get("InterruptedTurn"));
        }

        Changed?.Invoke(this);
    }

    private async Task RestoreHistoryEntryAsync(SessionHistoryEntry entry, ChatImageStore store, CancellationToken token)
    {
        var record = entry.Record;
        ToolImagePresentation? tool = null;
        IReadOnlyList<AttachmentPreview>? attachments = null;
        var preparation = new ChatImagePreparation(store, () => _legacyImages.Value);
        if (record is { Kind: "tool_completed", CallId: { } callId } && Transcript.ToolDetails(record.TurnId, callId) is { } details)
        {
            var completed = new ToolCompleted(callId, record.Result ?? string.Empty, record.IsError == true);
            tool = await preparation.PrepareToolAsync(details, completed, (null, token));
        }
        else if (record is { Kind: "notice", Code: "desktop_attachments" or "desktop_captured_image" or "desktop_tool_images" })
        {
            attachments = await preparation.RestoreAsync(record, token);
        }

        Transcript.Restore(entry, tool, attachments);
    }

    internal void SetSelection(BackendProfile profile, PermissionMode mode)
    {
        if (CanSend)
        {
            mode = ProjectFolderAccess.NormalizeMode(profile.Kind, ProjectFolders is not null, mode);
            if ((Session.NextProfile ?? Session.Profile) != profile || (Session.NextMode ?? Session.Mode) != mode)
                ProposalReview.Reset();
            Session = Session with { NextProfile = profile, NextMode = mode, SelectionRevision = Guid.NewGuid() };
            Changed?.Invoke(this);
        }
    }

    internal async Task ReloadProfileAsync(BackendProfile profile)
    {
        if (IsRunning || Session.Profile == profile)
        {
            return;
        }

        ProposalReview.Reset();
        await DisposeAgentAsync();

        Session = Session with { Profile = profile };
    }

    internal void SetAutoMerge(AutoMergeMode mode) => Session = Session with { AutoMerge = mode };

    internal bool Start(string prompt, CancellationToken token, WorktreeAutoMerge? autoMerge = null)
    {
        var submission = new ChatSubmission(prompt, Session.NextProfile ?? Session.Profile, Session.NextMode ?? Session.Mode)
        {
            Options = Session.Options
        };
        return Start(submission, token, autoMerge);
    }

    internal void SetOptions(ChatOptions options, IReadOnlyList<QueuedAutoSkill>? pending = null)
    {
        if (Session.Options.Planning != options.Planning)
            ProposalReview.Reset();
        Session = Session with { Options = options, PendingAutoSkills = pending ?? Session.PendingAutoSkills };
        Changed?.Invoke(this);
    }

    internal async Task SetPendingContextAsync(string? context, CancellationToken token)
    {
        if (IsRunning || !CanSend)
        {
            throw new AgentBackendException("handoff_target_unavailable", "The target chat is busy or read-only.");
        }

        await EnsureWritableAsync(token);
        var updated = Session with { PendingContext = context };
        if (Persist is { } save)
        {
            await save(updated, token);
        }

        Session = updated with { ChatAutoApprove = Session.ChatAutoApprove, ChatAutoApproveAllOrdinary = Session.ChatAutoApproveAllOrdinary, ChatAutoApproveMcp = Session.ChatAutoApproveMcp, ChatAutoApproveRevision = Session.ChatAutoApproveRevision };
        Changed?.Invoke(this);
    }

    internal bool Start(ChatSubmission submission, CancellationToken token, WorktreeAutoMerge? autoMerge = null) =>
        CanCompose && _leadSupervisor is null && StartCore(submission, token, autoMerge);

    internal bool StartReviewedResponse(Guid turn, ChatSubmission submission, CancellationToken token)
    {
        if (!HasResponseReview || ResponseReviewTurn != turn || _leadSupervisor is not null ||
            (Session is not { Profile.Kind: BackendKind.OpenAi, Mode: PermissionMode.Plan } && !ProposalReview.BlocksOutbox) ||
            submission.Profile != Session.Profile ||
            submission.Mode is not (PermissionMode.Plan or PermissionMode.Manual or PermissionMode.AcceptEdits) || submission.Continuation ||
            submission.Mode != PermissionMode.Plan && (!CanApproveResponseReview || ProposalReview.BlocksFinalApproval))
            return false;
        if (submission.Mode == PermissionMode.Plan)
        {
            if (ProposalReview.BlocksOutbox && submission.ProposalFeedbackToken is null)
            {
                var key = new ProposalReviewKey(turn, null, submission.Profile);
                var feedback = ProposalReview.BeginRecoveryFeedback(key, submission.Prompt);
                if (feedback is null)
                    return false;
                submission = submission with { ProposalFeedbackToken = feedback };
            }
            _awaitingRevisedPlan = turn;
            Transcript.DiscardResponseReview(turn);
            if (StartCore(submission, token, null, turn))
                return true;
            Changed?.Invoke(this);
            return false;
        }
        var prior = _awaitingRevisedPlan;
        _awaitingRevisedPlan = null;
        ProposalReview.Discard();
        if (StartCore(submission, token, null, turn))
            return true;
        _awaitingRevisedPlan = prior;
        return false;
    }

    internal bool DiscardResponseReview(Guid turn)
    {
        if (!HasResponseReview || ResponseReviewTurn != turn)
            return false;
        if (Transcript.ReviewableResponse is { } review)
            Transcript.DiscardResponseReview(review);
        _awaitingRevisedPlan = null;
        ProposalReview.Discard();
        Changed?.Invoke(this);
        return true;
    }

    internal bool DiscardNativeProposalReview(PendingApproval pending)
    {
        if (!InteractivePlanReview || Approval != pending || !pending.Call.IsPlanReview ||
            !ProposalReview.BlocksOutbox || pending.Decision is not null ||
            _nativeProposalRetirement is not { Closed: false } retirement || _turnCancellation is not { } cancellation)
            return false;

        // Reserve the exact current runtime before starting asynchronous local
        // persistence. Reject new positive decisions immediately, but do not
        // release the pending native denial until durable intent is attempted.
        _nativeProposalDiscardPaused = true;
        lock (retirement)
            retirement.Retiring = true;
        _nativeDiscardIntent = PrepareNativeDiscardAsync(Access, pending, retirement, cancellation);
        return true;
    }

    private async Task<RetirementIntent> PrepareNativeDiscardAsync(SessionAccess owner, PendingApproval pending,
        NativeProposalRetirement retirement, CancellationTokenSource cancellation)
    {
        string? marker = null;
        Exception? failure = null;
        try
        {
            // Local filesystem and lease I/O run off the dispatcher. A failed
            // or interrupted marker write is never treated as a successful join.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            marker = await Task.Run(() => _persistence.MarkRetirementAsync(owner, deadline.Token));
        }
        catch (Exception error)
        {
            failure = error;
        }

        lock (retirement)
            retirement.Retired = true;
        pending.Respond(new ApprovalDecision(false));
        foreach (var other in _approvals.ToArray())
            if (other != pending)
                other.Respond(new ApprovalDecision(false));
        // Give the provider a bounded chance to receive the genuine denial,
        // with durable intent already present whenever the filesystem allowed it.
        cancellation.CancelAfter(TimeSpan.FromSeconds(2));
        _tools?.Diagnostics?.Revoke();
        ProposalReview.Discard();
        _awaitingRevisedPlan = null;
        return new RetirementIntent(owner, marker, failure);
    }

    internal async Task<DelegationResult> ExecuteDelegatedAsync(string prompt, CancellationToken token)
    {
        if (IsRunning || !CanCompose)
        {
            return new DelegationResult(TurnStatus.Failed, string.Empty);
        }

        return await ExecuteDelegatedCoreAsync(prompt, token);
    }

    private async Task<DelegationResult> ExecuteDelegatedCoreAsync(string prompt, CancellationToken token)
    {
        _delegatedExecution = true;
        try
        {
            var submission = new ChatSubmission(prompt, Session.Profile, Session.Mode) { Options = Session.Options };
            if (!StartCore(submission, token, null) || _run is not { } completion)
            {
                return new DelegationResult(TurnStatus.Failed, string.Empty);
            }

            await completion;
            return new DelegationResult(_lastTurnStatus, Transcript.LatestReply);
        }
        finally
        {
            _delegatedExecution = false;
            Changed?.Invoke(this);
        }
    }

    internal async Task<DelegationResult> ExecuteLeadAsync(string prompt, IDisposable lease, CancellationToken token)
    {
        if (!Session.LeadWorker || IsRunning || !CanCompose || Outbox.Items.Count != 0 ||
            lease is not Lead.LeadExecutionLease.Reservation reservation || !reservation.Matches(Root, WorkingDirectory))
        {
            return new DelegationResult(TurnStatus.Failed, string.Empty);
        }
        _leadExecution = true;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _leadCompletion = completion;
        try
        {
            return await ExecuteDelegatedCoreAsync(prompt, token);
        }
        finally
        {
            try
            {
                await DisposeAgentAsync();
            }
            finally
            {
                _leadExecution = false;
                _leadCompletion = null;
                completion.TrySetResult();
                Changed?.Invoke(this);
            }
        }
    }

    internal async Task<PermissionMode> PrepareLeadParentAsync(BackendProfile profile, PermissionMode mode, CancellationToken token)
    {
        if (IsRunning || IsDraft || !CanCompose || Outbox.Items.Count != 0 || LeadPinned || HasBackgroundWork || Session.ForkBackendSessionId is not null)
        {
            throw new InvalidOperationException("The lead parent is not idle and writable.");
        }
        var submission = new ChatSubmission(string.Empty, profile, mode)
        {
            LeadRequestId = Guid.NewGuid(), Options = Session.Options
        };
        await Access.EnsureWritableAsync(token);
        var configuration = (Configuration, _allowMcp == true);
        await ApplySelectionAsync(submission, configuration, token);
        var saved = Session with { NextProfile = profile, NextMode = Session.Mode, SelectionRevision = Guid.NewGuid() };
        if (Persist is { } persist)
        {
            await persist(saved, token);
        }
        Session = saved with { ChatAutoApprove = Session.ChatAutoApprove, ChatAutoApproveAllOrdinary = Session.ChatAutoApproveAllOrdinary, ChatAutoApproveMcp = Session.ChatAutoApproveMcp, ChatAutoApproveRevision = Session.ChatAutoApproveRevision };
        Changed?.Invoke(this);
        return Session.Mode;
    }

    internal async Task<Lead.LeadSupervisorReport> ExecuteLeadSupervisorAsync(ChatSubmission submission,
        Lead.LeadPlanCapture capture, CancellationToken token, CancellationToken dispatch = default)
    {
        if (!LeadPinned || IsRunning || !CanCompose || Outbox.Items.Count != 0 || _leadSupervisor is not null ||
            submission.LeadRequestId is null || !Session.Profile.SameAccount(submission.Profile))
        {
            return new Lead.LeadSupervisorReport(TurnStatus.Failed, null, string.Empty);
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _leadCompletion = completion;
        _leadSupervisorCancellation = lifetime;
        _leadSupervisor = capture;
        try
        {
            using var admission = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, dispatch);
            using var lease = await _persistence.LockLeadAsync(HasWorktree ? Worktree : null, admission.Token);
            await Access.EnsureWritableAsync(admission.Token);
            admission.Token.ThrowIfCancellationRequested();
            if (submission.Mode != (Session.NextMode ?? Session.Mode) ||
                !submission.Profile.SameAccount(Session.NextProfile ?? Session.Profile))
            {
                return new Lead.LeadSupervisorReport(TurnStatus.Failed, null, string.Empty)
                { Error = "The selected provider or permissions changed. Retry with the current selection." };
            }
            try
            {
                if (!StartCore(submission, lifetime.Token, null) || _run is not { } run)
                {
                    return new Lead.LeadSupervisorReport(TurnStatus.Failed, null, string.Empty);
                }
                await run;
                var status = _lastTurnStatus;
                var hadBackground = false;
                while (!_disposing && !lifetime.IsCancellationRequested)
                {
                    if (_agent is { HasPendingTurn: true })
                    {
                        if (!StartCore(ContinuationSubmission(), lifetime.Token, null) || _run is not { } continuation)
                        {
                            break;
                        }
                        await continuation;
                        if (status == TurnStatus.Completed)
                        {
                            status = _lastTurnStatus;
                        }
                    }
                    else if (_agent is { BackgroundTasks.Count: > 0 })
                    {
                        hadBackground = true;
                        await Task.Delay(100, lifetime.Token);
                    }
                    else if (hadBackground)
                    {
                        hadBackground = false;
                        await Task.Delay(250, lifetime.Token);
                    }
                    else
                    {
                        break;
                    }
                }
                status = lifetime.IsCancellationRequested ? TurnStatus.Cancelled : status;
                capture.Close();
                return new Lead.LeadSupervisorReport(status, status == TurnStatus.Completed ? capture.Plan : null, Transcript.LatestReply)
                { Error = status == TurnStatus.Completed && capture.Attempted && capture.Plan is null
                    ? "No valid lead plan was accepted. Inspect the chat and retry." : null };
            }
            finally
            {
                capture.Close();
                await DisposeAgentAsync();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested || dispatch.IsCancellationRequested)
        {
            capture.Close();
            return new Lead.LeadSupervisorReport(TurnStatus.Cancelled, null, string.Empty);
        }
        finally
        {
            _leadSupervisor = null;
            _leadSupervisorCancellation = null;
            _leadCompletion = null;
            completion.TrySetResult();
            Changed?.Invoke(this);
        }
    }

    private bool StartCore(ChatSubmission submission, CancellationToken token, WorktreeAutoMerge? autoMerge, Guid? reviewedTurn = null)
    {
        if (IsDraft || !CanSend || _disposing ||
            !submission.Continuation && string.IsNullOrWhiteSpace(submission.Prompt) && submission.Attachments.Count == 0)
        {
            return false;
        }

        if (reviewedTurn is not null && (!HasResponseReview || ResponseReviewTurn != reviewedTurn))
            return false;
        var awaitingReview = HasPendingResponseReview && reviewedTurn is null && !ProposalReview.IsControlledContinuation(submission);
        if (awaitingReview && (submission.Continuation || _delegatedExecution || _leadExecution || _leadSupervisor is not null))
            return false;
        _runToken = token;
        submission = submission with { ProjectInstructions = ReadProjectInstructions?.Invoke() };
        if (IsRunning || awaitingReview)
        {
            var pending = new PendingMessage(submission, autoMerge);
            Outbox.Items.Add(pending);
            Changed?.Invoke(this);
            return true;
        }

        if (!submission.Continuation)
            _nativeProposalDiscardPaused = false;
        _busy = true;
        _status = ProjectStatus.Running;
        _run = DrainAsync((submission, autoMerge), token);
        return true;
    }

    internal async Task TakeoverAsync(CancellationToken token)
    {
        if (IsRunning || PreventRetirement || !CanTakeOver || Access.ActiveLease is not { } expected)
        {
            return;
        }

        _unityDiagnosticAccess?.Revoke();
        await DisposeAgentAsync();

        var acquired = await _persistence.TakeoverAsync(expected, token);
        await Access.DisposeAsync();
        _access = acquired;
        _ownershipLost = false;
        _status = ProjectStatus.Idle;
        await RefreshHistoryAsync(token);
    }

    internal async Task ReconnectAsync(CancellationToken token)
    {
        if (IsRunning || PreventRetirement)
        {
            return;
        }

        if (IsWritable)
        {
            await RefreshWorktreeAsync(token);
            return;
        }

        _unityDiagnosticAccess?.Revoke();
        await DisposeAgentAsync();

        var acquired = await _persistence.AcquireAsync(Session, token);
        await Access.DisposeAsync();
        if (_ownershipLost)
        {
            Transcript = new ChatTranscript();
            _loadedRuntimes = 0;
        }

        _access = acquired;
        _ownershipLost = false;
        _status = ProjectStatus.Idle;
        await RefreshWorktreeAsync(token);
        await RefreshHistoryAsync(token);
    }

    internal async Task SetPreviewLeaseAsync(bool otherOwner, CancellationToken token)
    {
        if (IsRunning || !IsWritable)
        {
            return;
        }
        if (otherOwner)
        {
            var readOnly = await _persistence.AcquireAsync(Session, token);
            _previewOwner = _access;
            _access = readOnly;
        }
        else
        {
            await Access.DisposeAsync();
            _ownershipLost = true;
            _status = ProjectStatus.Stalled;
        }
        Changed?.Invoke(this);
    }

    internal void Cancel(bool force)
    {
        ProposalReview.Reset();
        _leadSupervisorCancellation?.Cancel();
        var requested = force ? _agent?.ForceStopTurn() : _agent?.CancelTurn();
        if (requested != true)
        {
            _turnCancellation?.Cancel();
        }
    }

    internal bool RestartsBackend(ChatSubmission submission) =>
        _agent is not null && (Session.Profile != submission.Profile || !Session.Profile.SameAccount(submission.Profile) ||
            Session.AppliedUnityDiagnostics != (UnityDiagnosticsFor(submission.LeadRequestId.HasValue) is not null));

    internal async Task StopBackgroundWorkAsync()
    {
        if (!IsRunning && !_leadExecution && _leadSupervisor is null && HasBackgroundWork)
        {
            await DisposeAgentAsync();
            Changed?.Invoke(this);
        }
    }

    internal void RemoveMessage(PendingMessage message)
    {
        if (!message.Sending && Outbox.Items.Remove(message))
        {
            Changed?.Invoke(this);
        }
    }

    internal Task SendPendingAsync(PendingMessage message, Func<Task<bool>> confirm)
    {
        if (_pendingSend is { IsCompleted: false })
        {
            return Task.CompletedTask;
        }

        _pendingSend = SendPendingCoreAsync(message, confirm);
        return _pendingSend;
    }

    private async Task SendPendingCoreAsync(PendingMessage message, Func<Task<bool>> confirm)
    {
        if (!CanCompose || Approval != null || HasPendingResponseReview || _disposing || _sending != null ||
            _nativeProposalDiscardPaused && IsRunning || !Outbox.Items.Contains(message))
        {
            return;
        }

        var submission = message.Submission;
        if (!IsRunning)
        {
            if (Outbox.Items.Remove(message) && !StartCore(submission, _runToken, message.Merge))
            {
                Outbox.Items.Add(message);
            }
            return;
        }

        var turn = _turnCancellation;
        var input = _input;
        var compatible = submission.Profile == Session.Profile && submission.Mode == Session.Mode &&
            submission.Options == Session.Options && !submission.Prompt.StartsWith('/') && Session.PendingAutoSkills?.Count is not > 0;
        if (input is not { Available: true } || !compatible)
        {
            if (await confirm() && !_disposing && turn == _turnCancellation && IsRunning && CanCompose && Approval == null && !HasPendingResponseReview && Outbox.Items.Remove(message))
            {
                message.Failed = false;
                message.Unconfirmed = false;
                Outbox.Items.Insert(0, message);
                Cancel(false);
                Changed?.Invoke(this);
            }
            return;
        }

        message.Sending = true;
        _sending = message;
        Changed?.Invoke(this);
        try
        {
            await EnsureWritableAsync(_runToken);
            if (HasWorktree)
            {
                await VerifyWorkingDirectoryAsync(_runToken);
            }
            if (input != _input || turn != _turnCancellation || Approval != null || _disposing || HasPendingResponseReview)
            {
                message.Failed = true;
                return;
            }
            var preparation = new ChatImagePreparation(_persistence.Images(Access.Metadata.Id));
            _sendingAttachments = await preparation.PrepareUserAsync(submission.Attachments, _runToken);
            if (input != _input || turn != _turnCancellation || Approval != null || _disposing || HasPendingResponseReview)
            {
                message.Failed = true;
                return;
            }

            var prompt = ChatContext.Compose(submission, null);
            var images = submission.Attachments.Select(file => file.Image).OfType<TurnImage>().ToArray();
            var wasUndelivered = message.CanRestoreDraft && !message.Unconfirmed;
            message.CanRestoreDraft = false;
            var result = await input.SendAsync(prompt, images);
            if (result == InputDelivery.Delivered)
            {
                Outbox.Items.Remove(message);
            }
            else
            {
                message.Failed = true;
                message.Unconfirmed |= result == InputDelivery.Unconfirmed;
                message.CanRestoreDraft = wasUndelivered && result == InputDelivery.Rejected;
                if (message.Unconfirmed)
                {
                    Transcript.Add("SpeakerError", UiText.Get("DeliveryUnknown"));
                }
            }
        }
        catch (Exception)
        {
            message.Failed = true;
            throw;
        }
        finally
        {
            _sending = null;
            _sendingAttachments = [];
            message.Sending = false;
            if (!_disposing && message.Failed && message.CanRestoreDraft && !message.Unconfirmed && RestoreDraft is { } restore &&
                Outbox.Items.Remove(message))
            {
                restore(submission);
            }
            Changed?.Invoke(this);
        }
    }

    internal void ClearQueue()
    {
        Outbox.ClearQueue();
        Changed?.Invoke(this);
    }

    internal async Task StopSendingAsync()
    {
        _disposing = true;
        _unityDiagnosticAccess?.Revoke();
        if (!_retiredRuntimeCleanupUncertain || IsRunning)
            Cancel(true);
        if (_run is { } run)
        {
            await run;
        }
        if (_pendingSend is { } pendingSend)
        {
            await pendingSend.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopSendingAsync();
            if (_leadCompletion is { } pendingLead)
            {
                await pendingLead.Task;
            }
            if (_retiredRuntimeCleanupUncertain)
                throw ChatPersistence.RetirementBlocked();
            Outbox.Items.Clear();
            await DisposeAgentAsync();
        }
        finally
        {
            if (_retiredRuntimeCleanupUncertain)
            {
                // A repeated DisposeAsync may be an idempotent no-op after a
                // failed join. It is not proof that the old process is dead.
                RetiredRuntimeQuarantine.TryAdd(Session.ActiveRuntime, this);
            }
            else
            {
                if (_access is not null)
                {
                    await _access.DisposeAsync();
                }
                LeadOwnershipGate.Dispose();
                if (_previewOwner is { } owner)
                {
                    await owner.DisposeAsync();
                }
                if (_legacyImages.IsValueCreated)
                {
                    try
                    {
                        Directory.Delete(_legacyImages.Value.DirectoryPath, recursive: true);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
    }

    private async Task DrainAsync((ChatSubmission Submission, WorktreeAutoMerge? AutoMerge) next, CancellationToken token)
    {
        do
        {
            _status = ProjectStatus.Running;
            using var turn = CancellationTokenSource.CreateLinkedTokenSource(token);
            _turnCancellation = turn;
            StartedAt = DateTimeOffset.UtcNow;
            Changed?.Invoke(this);
            await RunAsync(next.Submission, next.AutoMerge, turn.Token);
            if (_nativeProposalDiscardPaused)
            {
                // The old host remains terminal even if a callback outlives the
                // turn. Join its lifetime before exposing an idle, sendable chat.
                _retiredRuntimeCleanupUncertain = true;
                // The provider can finish or be cancelled while the marker
                // write is still in flight. Join that exact admission first.
                var intent = await _nativeDiscardIntent!;
                var failure = intent.Failure;
                try
                {
                    // Even if durable marking failed, stop and revoke the old
                    // runtime; retain its lease unless the join is proven.
                    await DisposeRetiredAgentAsync();
                    if (!ReferenceEquals(intent.Owner, Access) || intent.Owner.Metadata.Id != Session.ActiveRuntime)
                        throw ChatPersistence.RetirementBlocked();
                    if (intent.Marker is { } marker)
                        await _persistence.ClearRetirementAsync(intent.Owner, marker);
                }
                catch (Exception error)
                {
                    failure = failure is null ? error : new AggregateException(failure, error);
                }
                _nativeDiscardIntent = null;
                if (failure is null)
                {
                    _retiredRuntimeCleanupUncertain = false;
                    ReleaseFolderUseIfIdle();
                }
                else
                {
                    RetiredRuntimeQuarantine.TryAdd(Session.ActiveRuntime, this);
                    _status = ProjectStatus.Error;
                    Transcript.RecordError("desktop_retired_runtime_cleanup_failed");
                }
            }
            _turnCancellation = null;
        }
        while (!_disposing && !token.IsCancellationRequested && CanSend && TakeNext(out next));

        _input = null;
        _busy = false;
        Changed?.Invoke(this);
        if (!_disposing && _agent is { HasPendingTurn: true })
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(StartContinuation);
        }
    }

    private bool TakeNext(out (ChatSubmission Submission, WorktreeAutoMerge? AutoMerge) next)
    {
        if (_nativeProposalDiscardPaused)
        {
            next = default;
            return false;
        }
        if (_agent is { HasPendingTurn: true })
        {
            var continuation = ContinuationSubmission();
            if (!HasPendingResponseReview || ProposalReview.IsControlledContinuation(continuation))
            {
                next = (continuation, null);
                return true;
            }
        }
        if (HasPendingResponseReview)
        {
            next = default;
            return false;
        }

        var pending = Outbox.TakeNext();
        next = pending == null ? default : (pending.Submission, pending.Merge);
        return pending != null;
    }

    private ChatSubmission ContinuationSubmission() =>
        new(string.Empty, Session.Profile, Session.Mode) { Options = Session.Options, Continuation = true, LeadRequestId = _leadSupervisor?.Request,
            ProposalFeedbackToken = ProposalReview.NativeFollowUpToken(string.Empty, Session.Profile, Session.Mode, continuation: true) };

    private void StartContinuation()
    {
        if (_disposing || IsDraft || IsRunning || _leadExecution || _leadSupervisor is not null || !CanSend ||
            _nativeProposalDiscardPaused || _agent is not { HasPendingTurn: true })
        {
            return;
        }

        var continuation = ContinuationSubmission();
        if (!HasPendingResponseReview || ProposalReview.IsControlledContinuation(continuation))
            StartCore(continuation, _runToken, null);
    }

    private async Task DisposeAgentAsync()
    {
        _disposingAgents++;
        var agent = _agent;
        _agent = null;
        try
        {
            if (agent is not null)
                await agent.DisposeAsync();
            await DisposeToolsAsync();
            if (_backgroundTasks.Count > 0)
            {
                _backgroundTasks = [];
                Changed?.Invoke(this);
            }
        }
        catch
        {
            // A failed native drain is not proof that its old folder authority
            // is gone. Retain the share rather than advertise a completed revoke.
            if (_folderUse is not null) _folderUseUncertain = true;
            throw;
        }
        finally
        {
            _disposingAgents--;
            ReleaseFolderUseIfIdle();
        }
    }

    private void ReleaseFolderUseIfIdle()
    {
        if (_folderTurnActive || _folderUseUncertain || _disposingAgents != 0 ||
            _nativeDiscardIntent is not null || _retiredRuntimeCleanupUncertain ||
            _agent is { HasPendingTurn: true } || _agent?.BackgroundTasks.Count > 0)
            return;
        Interlocked.Exchange(ref _folderUse, null)?.Dispose();
    }

    private async Task DisposeRetiredAgentAsync()
    {
        // Run tool revocation even if joining the retired backend fails. Keep
        // its reference until a successful join and never clear the failure latch
        // merely because a subsequent provider selection was requested.
        var agent = _agent;
        Exception? failure = null;
        try
        {
            if (agent is not null)
            {
                await agent.DisposeAsync();
                _agent = null;
            }
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            try
            {
                await DisposeToolsAsync();
            }
            catch (Exception error)
            {
                failure = failure is null ? error : new AggregateException(failure, error);
            }
            _backgroundTasks = [];
            Changed?.Invoke(this);
        }
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private async Task DisposeToolsAsync()
    {
        if (_tools is { } tools)
        {
            _tools = null;
            tools.Diagnostics?.Revoke();
            if (tools.Mcp is { } hub)
            {
                await hub.DisposeAsync();
            }
        }
    }

    private async Task RunAsync(ChatSubmission submission, WorktreeAutoMerge? autoMerge, CancellationToken token)
    {
        DelegationReply? reply = null;
        var next = submission;
        _lastTurnStatus = TurnStatus.Failed;
        try
        {
            TurnStatus status;
            while (true)
            {
                _input = null;
                _receivedOutput = false;
                token.ThrowIfCancellationRequested();
                status = await RunProviderTurnAsync(next, autoMerge, token);
                _lastTurnStatus = status;
                if (_nativeProposalDiscardPaused)
                    break;
                var followUp = Session.LeadReadOnly ? null : _review.Next(Session.Profile.Kind, Session.Mode);
                if (status == TurnStatus.Completed && followUp is { } continuation && !_disposing && CanSend)
                {
                    token.ThrowIfCancellationRequested();
                    StartedAt = DateTimeOffset.UtcNow;
                    next = new ChatSubmission(continuation.Prompt, Session.Profile, continuation.Mode)
                    {
                        Options = next.Options, ProjectInstructions = next.ProjectInstructions, LeadRequestId = next.LeadRequestId,
                        ProposalFeedbackToken = ProposalReview.NativeFollowUpToken(continuation.Prompt, Session.Profile, continuation.Mode)
                    };
                    continue;
                }
                if (reply is { } returned)
                {
                    reply = null;
                    await returned.Complete(status);
                }

                if (status != TurnStatus.Completed || _delegation.IsEmpty || RunDelegations is not { } run)
                {
                    break;
                }

                var requests = _delegation.ToArray();
                _delegation.Clear();
                reply = await run(this, requests, token);
                if (reply is null)
                {
                    break;
                }

                var label = UiText.Get("DelegationResults");
                next = new ChatSubmission(label, Session.Profile, Session.Mode)
                {
                    Options = Session.Options,
                    ProjectInstructions = submission.ProjectInstructions,
                    DelegatedContext = reply.Context
                };
            }

            _status = status switch
            {
                TurnStatus.RateLimited => ProjectStatus.RateLimited,
                TurnStatus.Failed or TurnStatus.TimedOut => ProjectStatus.Error,
                _ => ProjectStatus.Idle
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _lastTurnStatus = TurnStatus.Cancelled;
            _status = ProjectStatus.Idle;
        }
        catch (SessionOwnershipException)
        {
            _lastTurnStatus = TurnStatus.Failed;
            _ownershipLost = true;
            _status = ProjectStatus.Error;
            Transcript.RecordError("desktop_chat_ownership_lost");
        }
        catch (AgentBackendException error)
        {
            _lastTurnStatus = TurnStatus.Failed;
            _ownershipLost |= error.Code == "desktop_chat_ownership_lost";
            _status = ProjectStatus.Error;
            Transcript.RecordError(error.Code);
        }
        catch (Exception)
        {
            _lastTurnStatus = TurnStatus.Failed;
            _status = ProjectStatus.Error;
            Transcript.RecordError(null);
            try
            {
                await Access.EnsureWritableAsync(token);
            }
            catch (SessionOwnershipException)
            {
                _ownershipLost = true;
            }
            catch (Exception)
            {
            }
        }
        finally
        {
            if (_lastTurnStatus != TurnStatus.Completed)
                ProposalReview.Reset();
            if (!_delegatedExecution && _leadSupervisor is null && !next.Continuation && ReferenceEquals(next, submission) &&
                _input is null && _lastTurnStatus != TurnStatus.Completed && RestoreDraft is { } restore)
            {
                await Task.Yield();
                restore(submission);
            }
            else if (!_disposing && !_delegatedExecution && _leadSupervisor is null && !next.Continuation && !_receivedOutput && _input?.Accepted != true &&
                _lastTurnStatus is TurnStatus.Failed or TurnStatus.RateLimited or TurnStatus.TimedOut)
            {
                var failed = new PendingMessage(next, autoMerge)
                {
                    Failed = true, CanRestoreDraft = ReferenceEquals(next, submission) && _input is null
                };
                Outbox.Items.Add(failed);
            }
            _delegation.Clear();
            if (HasWorktree && WorktreeAvailable && !Directory.Exists(WorkingDirectory))
            {
                WorktreeAvailable = false;
            }

            if (reply is { } pending)
            {
                await pending.Complete(_lastTurnStatus);
            }
        }
    }

    private async Task<TurnStatus> RunProviderTurnAsync(ChatSubmission submission, WorktreeAutoMerge? autoMerge, CancellationToken token)
    {
        if (ProjectFolders is not { } folders)
            return await RunProviderTurnCoreAsync(submission, autoMerge, token);

        _folderUse ??= await folders.AcquireUseAsync(token);
        _folderTurnActive = true;
        try { return await RunProviderTurnCoreAsync(submission, autoMerge, token); }
        finally
        {
            _folderTurnActive = false;
            ReleaseFolderUseIfIdle();
        }
    }

    private async Task<TurnStatus> RunProviderTurnCoreAsync(ChatSubmission submission, WorktreeAutoMerge? autoMerge, CancellationToken token)
    {
        if (InteractivePlanReview)
            ProposalReview.BeginSubmission(submission);
        var sharedWorktree = Session.LeadWorktreeOwner;
        using var project = HasWorktree || sharedWorktree.HasValue || _leadExecution || _leadSupervisor is not null
            ? null : await _persistence.LockProjectTurnAsync(token);
        var session = Worktree;
        WorktreeReview? before;
        TurnStatus status;
        using (!_leadExecution && _leadSupervisor is null && (HasWorktree || sharedWorktree.HasValue)
            ? _persistence.LockWorktree(Access.Metadata, sharedWorktree ?? Session.Id) : null)
        {
            await Access.EnsureWritableAsync(token);
            var configuration = (Configuration, _allowMcp == true);
            if (!submission.Continuation)
            {
                await ApplySelectionAsync(submission, configuration, token);
            }

            before = autoMerge is null ? null : await autoMerge.CaptureAsync(Root, session, token);
            _approvedMode = null;
            _review = new PlanFollowUp();
            status = await RunTurnAsync(submission, configuration, token);
        }

        if (autoMerge is not null)
        {
            var work = (session, before, status);
            await autoMerge.CompleteAsync(Root, work, token);
        }

        if (status == TurnStatus.Completed && _approvedMode is { } selected && !_disposing && CanSend)
        {
            _approvedMode = null;
            if (!selected.IsPlanReview || _review.Next(Session.Profile.Kind, Session.Mode) is { } followUp && followUp.Mode == selected.Mode)
                await CommitApprovedModeAsync(selected);
        }

        return status;
    }

    private async Task ApplySelectionAsync(ChatSubmission submission, (ProjectConfiguration Configuration, bool McpAllowed) turn,
        CancellationToken token)
    {
        var profile = submission.Profile;
        var switching = !Session.Profile.SameAccount(profile);
        var servers = submission.Options.DisabledServers;
        var previous = Access.Metadata;
        var skills = turn.Configuration.Skills;
        var snapshot = skills.AddCapabilities(previous.Capabilities);
        var updatedSkills = !snapshot.Features.SequenceEqual(previous.Capabilities.Features, StringComparer.Ordinal);
        var mode = submission.Mode == PermissionMode.BypassPermissions && (switching || !WorktreeAvailable)
            ? PermissionMode.Manual : ProjectFolderAccess.NormalizeMode(profile.Kind, ProjectFolders is not null, submission.Mode);
        var mcpRevision = turn.McpAllowed && ProjectConfigurations.AllowsMcp(mode) &&
            turn.Configuration.Servers.Any(name => !servers.Contains(name, StringComparer.Ordinal))
            ? turn.Configuration.McpSnapshot?.Revision : null;
        var updatedServers = profile.Kind == BackendKind.Codex && Transcript.BackendSessionId is not null &&
            (Session.AppliedMcpRevision != mcpRevision || mcpRevision is not null && !Session.AppliedDisabledServers.SequenceEqual(servers));
        var leadCatalog = submission.LeadRequestId.HasValue;
        var diagnosticCatalog = UnityDiagnosticsFor(leadCatalog) is not null;
        var changedDiagnostics = Session.AppliedUnityDiagnostics != diagnosticCatalog;
        var catalogChanged = (Session.LeadToolCatalog != leadCatalog || changedDiagnostics) &&
            profile.Kind == BackendKind.Codex && Transcript.BackendSessionId is not null;
        var toolChange = !switching && (updatedSkills || updatedServers || catalogChanged);
        if (LeadPinned && (switching || toolChange && _leadSupervisor is null))
        {
            throw new AgentBackendException("lead_parent_pinned", "Use a separate chat while the Lead Agent ledger owns this session.");
        }
        if (_agent is not null && (Session.Profile != profile || switching || toolChange || Session.LeadToolCatalog != leadCatalog || changedDiagnostics))
        {
            if (changedDiagnostics && HasBackgroundWork && !submission.AllowBackgroundRestart)
            {
                throw new AgentBackendException("background_restart_confirmation_required",
                    "Changing Unity diagnostics requires confirmation before stopping background tasks.");
            }

            await DisposeAgentAsync();
        }

        var selection = Session with { Profile = profile, Mode = mode, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision, LeadToolCatalog = leadCatalog, AppliedUnityDiagnostics = diagnosticCatalog };
        if (!switching && !toolChange)
        {
            if (Persist is { } save)
            {
                await save(selection, token);
            }

            Session = Session with { Profile = profile, Mode = mode, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision, LeadToolCatalog = leadCatalog, AppliedUnityDiagnostics = diagnosticCatalog };
            return;
        }

        await LeadOwnershipGate.WaitAsync(token);
        try
        {
            var carriedContext = Transcript.Context();
            if (leadCatalog && Session.PendingContext is { Length: > 0 } pendingContext)
            {
                carriedContext = carriedContext is null ? pendingContext : ChatContext.AppendContext(carriedContext, pendingContext);
            }
            var target = (profile, previous, skills, carriedContext);
            var next = await _persistence.CreateRuntimeAsync(Session, target, token);
            next = next with
            {
                Mode = mode, NextProfile = Session.NextProfile, NextMode = Session.NextMode, SelectionRevision = Session.SelectionRevision,
                ToolsChanged = toolChange, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision, LeadToolCatalog = leadCatalog,
                AppliedUnityDiagnostics = diagnosticCatalog
            };
            var access = await _persistence.AcquireAsync(next, token);
            try
            {
                await access.EnsureWritableAsync(token);
                await Access.EnsureWritableAsync(token);
                if (Persist is { } save)
                {
                    await save(next, token);
                }
            }
            catch
            {
                await access.DisposeAsync();
                throw;
            }

            var previousAccess = Access;
            _access = access;
            if (LeadPinned && LeadGeneration is { } generation)
            {
                LeadGenerationChanged?.Invoke(generation);
            }
            Session = next with { Options = Session.Options, PendingAutoSkills = Session.PendingAutoSkills,
                ChatAutoApprove = Session.ChatAutoApprove, ChatAutoApproveAllOrdinary = Session.ChatAutoApproveAllOrdinary, ChatAutoApproveMcp = Session.ChatAutoApproveMcp, ChatAutoApproveRevision = Session.ChatAutoApproveRevision };
            await previousAccess.DisposeAsync();
            _loadedRuntimes = next.PreviousRuntimes.Count;
            Transcript.BeginRuntime();
            Transcript.Add("SpeakerNotice", toolChange
                ? UiText.Get("ToolsUpdated") : UiText.Format("ProviderSwitched", profile.DisplayName));
            _mcpStatuses.Clear();
        }
        finally
        {
            LeadOwnershipGate.Release();
        }
    }

    private async Task<TurnStatus> RunTurnAsync(ChatSubmission submission, (ProjectConfiguration Configuration, bool McpAllowed) turn,
        CancellationToken token)
    {
        await VerifyWorkingDirectoryAsync(token);
        var context = Access.Metadata.CreateContext() with
        {
            BackendSessionId = Transcript.BackendSessionId,
            ForkBackendSessionId = Transcript.BackendSessionId is null ? Session.ForkBackendSessionId : null
        };
        if (submission.Continuation && _agent is not { HasPendingTurn: true })
        {
            return TurnStatus.Completed;
        }

        var scope = (context.WorkingDirectory, submission.Options, turn);
        var skills = turn.Configuration.Skills;
        var role = submission.LeadRequestId.HasValue ? null : Role;
        var bypass = Session.Mode == PermissionMode.BypassPermissions;
        var launchArguments = Session.Profile.Kind == BackendKind.Claude && CreateLaunchedBackend is not null
            ? ReadLaunchArguments?.Invoke() ?? [] : null;
        var fingerprint = launchArguments is null ? null : string.Join('\u001f', launchArguments);
        if (_agent is not null && fingerprint != _launchFingerprint && !submission.Continuation)
        {
            await DisposeAgentAsync();
        }

        var policy = await EnsureToolsAsync(scope, token);
        if (_agent is null)
        {
            var retirement = new NativeProposalRetirement();
            _nativeProposalRetirement = retirement;
            var host = new ChatHost(
                message => PublishAsync(message, retirement),
                (pending, added) => UpdateApprovalAsync(pending, added, retirement), AutomaticallyApprove)
            {
                Activity = new ActivityBridge(this, retirement), DenyPlanExit = Session.LeadReadOnly,
                ChatAutoApprove = TryChatAutoApproveAsync,
                Retired = () => retirement.Closed,
                ResponseSync = retirement
            };
            IAgentBackend backend;
            if (launchArguments is not null && CreateLaunchedBackend is { } launched)
            {
                var facts = new Launch.ClaudeStreamFacts();
                _facts = facts;
                Transcript.ResolveParent = facts.ParentOf;
                var launch = new Launch.ClaudeLaunch(launchArguments) { Facts = facts };
                backend = launched(Session.Profile, launch);
            }
            else
            {
                _facts = null;
                Transcript.ResolveParent = null;
                backend = _backend(Session.Profile);
            }

            _launchFingerprint = fingerprint;
            _agent = new AgentSession(backend, host, Access.CreateBinding());
        }

        if (bypass)
        {
            await VerifyWorkingDirectoryAsync(token);
        }

        IReadOnlyList<QueuedAutoSkill> autoSkills = submission.Continuation ? [] : Session.PendingAutoSkills ?? [];
        var prompt = string.Empty;
        if (!submission.Continuation)
        {
            prompt = ChatContext.Compose(submission, Session.PendingContext);
            if (ProjectFolders is { } folders)
            {
                var instructions = await folders.InstructionsAsync(token);
                prompt = ChatContext.AppendContext(prompt, instructions);
            }
            if (submission.DelegatedContext is { } delegationContext)
            {
                prompt = ChatContext.AppendContext(prompt, delegationContext);
            }

            prompt = PrepareSkills(prompt, (submission, skills), autoSkills);
            if (role is not null)
            {
                prompt = ChatContext.AppendContext(prompt, role.Instructions);
            }
        }

        var images = submission.Attachments.Select(attachment => attachment.Image).OfType<TurnImage>().ToArray();
        var request = new TurnRequest(prompt, context, Session.Mode)
        {
            ToolPolicy = policy, Execution = Execution, Images = images, Continuation = submission.Continuation, Input = _input = new TurnInput()
        };
        _displayPrompt = submission.Continuation ? null : submission.PresentationPrompt ?? submission.Prompt;
        var preparation = new ChatImagePreparation(_persistence.Images(Access.Metadata.Id));
        _displayAttachments = await preparation.PrepareUserAsync(submission.Attachments, token);
        Transcript.ModelLabel = Session.Profile.Model ?? Session.Profile.DisplayName;
        Transcript.Usage.FreeOfCharge = Session.Profile.Kind == BackendKind.OpenAi &&
            BackendProfile.ParseEndpoint(Session.Profile.Endpoint) is { IsLoopback: true };
        var finished = await _agent.RunTurnAsync(request, token);
        if (_facts?.TakeCost() is > 0m and var cost)
        {
            Transcript.Usage.AddCost(finished.TurnId, cost);
        }

        await Access.EnsureWritableAsync(token);
        var presentation = Transcript.Presentation(finished.TurnId, includeImages: false);
        var binding = Access.CreateBinding();
        for (var index = 0; index < presentation.Count; index++)
        {
            await binding.Store.AppendAsync(binding.Metadata.Id, presentation[index], token);
        }

        var saved = Access.ReadHistoryAsync(Transcript.HistoryPosition, token);
        await foreach (var entry in saved)
        {
            Transcript.Advance(entry);
        }

        if (finished.Status == TurnStatus.Completed && autoSkills.Count > 0)
        {
            var delivered = autoSkills.Select(skill => skill.Id).ToHashSet();
            var pending = PersistAutoSkillConsumption is { } consume
                ? await consume(delivered, token) : AutoSkillQueue.RemoveDelivered(Session.PendingAutoSkills, delivered);
            Session = Session with { PendingAutoSkills = pending };
        }

        if (finished.Status == TurnStatus.Completed && !submission.Continuation &&
            (Session.PendingContext is not null || Session.ForkBackendSessionId is not null))
        {
            var updated = Session with { PendingContext = null, ForkBackendSessionId = null };
            if (Persist is { } save)
            {
                await save(updated, token);
            }

            Session = Session with { PendingContext = null, ForkBackendSessionId = null };
        }

        return finished.Status;
    }

    private bool CanDelegate(IReadOnlyList<string> targets) =>
        !Session.LeadWorker && targets.Count > 0 && Session.DelegationDepth < (ReadMaxDelegationHops?.Invoke() ?? 4) && Session.Mode != PermissionMode.Plan;

    private async ValueTask<bool> TryChatAutoApproveAsync(PendingApproval pending, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var expected = Session;
        var optedIn = expected.HasCurrentAutoApprovalConsent && !_autoApprovalSuspended;
        var call = pending.Call;
        if (VerifyAutoApproval is not { } verify || Cards.RequestCards.Classify(call) != Cards.RequestCardKind.Permission ||
            !optedIn && (expected.Mode == PermissionMode.Plan || (ReadAllowRules?.Invoke().Count ?? 0) == 0))
            return false;

        bool RuntimeCurrent()
        {
            var current = Session;
            return !IsDraft && CanSend && !_disposing &&
                current.Id == expected.Id && current.ActiveRuntime == expected.ActiveRuntime &&
                current.Profile == expected.Profile && current.Mode == expected.Mode;
        }

        bool Admit(IReadOnlyList<ToolAllowRule> rules, bool durableOptIn, bool durableMcpScope)
        {
            token.ThrowIfCancellationRequested();
            if (!RuntimeCurrent())
                return false;

            var current = Session;
            if (optedIn && durableOptIn && CanSetAutoApproval && AutoApproveEnabled &&
                current.ChatAutoApproveRevision == expected.ChatAutoApproveRevision &&
                current.HasCurrentAutoApprovalConsent)
            {
                var registeredRead = _tools?.Policy.Registry.Tools.Any(tool =>
                    tool.Name == call.Name && tool.Effect == ToolEffect.Read && !tool.RequiresUnityGrant) == true;
                var registeredMcp = durableMcpScope && CurrentMcpApprovalTarget(call, expected);
                if (ChatAutoApprovalRules.Allows(call, expected.Profile.Kind, registeredRead, registeredMcp))
                {
                    token.ThrowIfCancellationRequested();
                    _chatAutoApproved = (pending.TurnId, call.Id, call.Name);
                    return true;
                }
            }

            var allowed = expected.Mode != PermissionMode.Plan && ToolAllowRuleMatcher.Matches(rules, (call.Name, call.ArgumentsJson), WorkingDirectory);
            token.ThrowIfCancellationRequested();
            return allowed;
        }

        try
        {
            return await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                RuntimeCurrent() ? verify(expected, Admit, token) : Task.FromResult(false));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or AgentBackendException or SessionOwnershipException or
            JsonException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private bool CurrentMcpApprovalTarget(ToolCall call, SavedSession expected)
    {
        var current = Session;
        if (!AutoApproveEnabled || !current.HasCurrentMcpApprovalScope(expected) || _allowMcp != true ||
            _tools is not { Mcp: { } hub } active || !ReferenceEquals(active.Key.Access, Access) ||
            !active.Key.McpAllowed || active.Key.Cwd != WorkingDirectory ||
            active.Key.McpRevision is not string revision || revision != current.AppliedMcpRevision ||
            revision != Configuration.McpSnapshot?.Revision ||
            active.Key.Disabled.Servers != string.Join('\u001f', current.AppliedDisabledServers))
            return false;

        return hub.ValidateArguments(call) &&
            hub.Tools.Any(tool => tool.Name == call.Name && tool.Effect == ToolEffect.Opaque && !tool.RequiresUnityGrant) &&
            active.Policy.Registry.Tools.Any(tool => tool.Name == call.Name && tool.Effect == ToolEffect.Opaque && !tool.RequiresUnityGrant);
    }

    private bool AutomaticallyApprove(ToolCall call)
    {
        if (call.IsPlanReview || UnityDiagnosticTools.NeedsApproval(call.Name) ||
            call.Name is "AskUserQuestion" or DesktopSessionTools.AskUser)
        {
            return false;
        }

        if (call.Name == DesktopSessionTools.SubmitLeadPlan)
        {
            return _leadSupervisor?.Validate(call) == true;
        }

        if (AutomaticallyApproveHandoff(call))
        {
            return true;
        }

        if (VerifyAutoApproval is not null)
            return false;
        var rules = ReadAllowRules?.Invoke() ?? [];
        var arguments = (call.Name, (string?)call.ArgumentsJson);
        return Session.Mode != PermissionMode.Plan && ToolAllowRuleMatcher.Matches(rules, arguments, WorkingDirectory);
    }

    private bool AutomaticallyApproveHandoff(ToolCall call)
    {
        if (call.Name != DesktopSessionTools.DelegateTask || Session.RolePreset is not { HandoffMode: RoleHandoffMode.Auto } role ||
            !CanDelegate(role.AllowedTargets))
        {
            return false;
        }

        try
        {
            var data = Newtonsoft.Json.Linq.JObject.Parse(call.ArgumentsJson);
            return ChatDelegation.Parse(data, role.AllowedTargets) is not null;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return false;
        }
    }

    private void QueueDelegation(ChatDelegation request)
    {
        if (!_delegation.Contains(request))
        {
            _delegation.Enqueue(request);
        }
    }

    private async Task VerifyWorkingDirectoryAsync(CancellationToken token)
    {
        if (ProjectFolders is { } folders)
        {
            if (HasWorktree || Session.Mode == PermissionMode.BypassPermissions)
                throw new AgentBackendException("shared_worktree", "Shared chats cannot use worktrees or bypass permissions.");
            if (Session.Profile.Kind == BackendKind.Codex && Session.Mode == PermissionMode.AcceptEdits &&
                !ProjectFolderAccess.SupportsCodexEdits)
                throw new AgentBackendException("codex_shared_edits", "Codex needs a newer Parley Core for multi-folder Accept Edits. Use Manual or Plan.");
            await folders.VerifyAsync(token);
        }
        if ((Session.LeadWorktreeOwner.HasValue && !await _persistence.VerifyLeadWorktreeAsync(Access.Metadata, Session, token)) ||
            (HasWorktree && !await RefreshWorktreeAsync(token)) ||
            Session.Mode == PermissionMode.BypassPermissions && !WorktreeAvailable)
        {
            throw new AgentBackendException("worktree_unavailable", "The saved session worktree could not be verified.");
        }
    }

    private string PrepareSkills(string prompt, (ChatSubmission Submission, SkillCatalog Skills) selection,
        IReadOnlyList<QueuedAutoSkill> pending)
    {
        var (submission, skills) = selection;
        var options = submission.Options;
        var available = skills.Skills.Select(skill => skill.Name).ToHashSet(StringComparer.Ordinal);
        var invocations = pending.Where(skill => available.Contains(skill.Name)).Select(skill => skill.Invocation).ToList();
        if (submission.Prompt.StartsWith('/') && submission.Prompt.Length > 1)
        {
            var text = submission.Prompt[1..];
            var name = AutoSkillQueue.SkillName(text);
            var native = Session.Profile.Kind == BackendKind.Claude && EnabledClaudeSkills.Any(skill => skill.Name == name);
            if (available.Contains(name) && !native)
            {
                invocations.Add(text);
            }
        }

        for (var index = invocations.Count - 1; index >= 0; index--)
        {
            var parts = invocations[index].Split(' ', 2);
            if (options.DisabledSkills.Contains(parts[0], StringComparer.Ordinal))
            {
                continue;
            }

            var args = parts.Length == 2 ? parts[1] : string.Empty;
            var invocation = new Parley.Core.Skills.SkillInvocation(parts[0], args);
            var instructions = skills.PreparePrompt(string.Empty, invocation, Access.Metadata.Capabilities);
            prompt = ChatContext.AppendContext(prompt, instructions);
        }

        return prompt;
    }

    private async Task<SessionToolPolicy> EnsureToolsAsync(
        (string Cwd, ChatOptions Options, (ProjectConfiguration Configuration, bool McpAllowed) Turn) scope, CancellationToken token)
    {
        var (cwd, options, turn) = scope;
        var targets = Role?.AllowedTargets ?? [];
        var lead = _leadSupervisor;
        var delegating = lead is null && CanDelegate(targets);
        var diagnosticAccess = Session.AppliedUnityDiagnostics ? UnityDiagnosticsFor(lead is not null) : null;
        var key = new ToolsKey(Access, cwd, Session.Mode, turn.McpAllowed, turn.Configuration.McpSnapshot?.Revision,
            (turn.Configuration.Skills, Access.Metadata.Capabilities),
            (string.Join('\u001f', options.DisabledServers), string.Join('\u001f', options.DisabledSkills),
                delegating ? string.Join('\u001f', targets) : null), lead, diagnosticAccess);
        if (_tools is { } current && current.Key == key)
        {
            return current.Policy;
        }

        await DisposeToolsAsync();
        var mcp = await ConnectMcpAsync(scope, token);
        try
        {
            (Action<ChatDelegation>, IReadOnlyList<string>)? delegation = delegating ? (QueueDelegation, targets) : null;
            var folders = Session.Profile.Kind == BackendKind.OpenAi && ProjectFolders is { } access
                ? new FolderTools(access) : null;
            var builtIn = new DesktopSessionTools(delegation, lead, folders);
            var diagnostics = UnityDiagnosticsClient is { } client && diagnosticAccess is not null
                ? new UnityDiagnosticTools(client, diagnosticAccess, Access) : null;
            var configuration = (Access.Metadata.Capabilities, mcp, options.DisabledSkills, diagnostics);
            var tools = new ConfiguredSessionTools(builtIn, turn.Configuration.Skills, configuration);
            var registry = new ToolRegistry(tools);
            var legacyMode = Session.Mode is PermissionMode.BypassPermissions or PermissionMode.DontAsk or PermissionMode.Auto;
            var policy = new SessionToolPolicy(Access, registry, tools)
            {
                UseLegacyPermissionModes = legacyMode,
                DiagnosticGrant = diagnostics?.Bind(registry)
            };
            _tools = (key, mcp, policy, diagnostics);
            return policy;
        }
        catch
        {
            if (mcp is not null)
            {
                await mcp.DisposeAsync();
            }

            throw;
        }
    }

    private sealed record ToolsKey(SessionAccess Access, string Cwd, PermissionMode Mode, bool McpAllowed, object? McpRevision,
        (object Skills, object Capabilities) Catalog, (string Servers, string Skills, string? Delegation) Disabled, Lead.LeadPlanCapture? Lead, UnityDiagnosticAccess? Diagnostics);

    private sealed class ActivityBridge(ProjectChat chat, NativeProposalRetirement retirement) : IBackgroundActivityHost
    {
        private void Post(Action apply) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!retirement.Closed && ReferenceEquals(retirement, chat._nativeProposalRetirement))
                apply();
        });

        public void OnBackgroundTurnPending() => Post(chat.StartContinuation);

        public void OnBackgroundTasksChanged(IReadOnlyList<BackgroundTask> tasks) =>
            Post(() => chat.ApplyBackgroundTasks(tasks));

        public void OnBackgroundTaskFinished(BackgroundTask task) =>
            Post(() => chat.ApplyBackgroundTaskFinished(task));
    }

    internal void ApplyBackgroundTasks(IReadOnlyList<BackgroundTask> tasks)
    {
        _backgroundTasks = tasks;
        ReleaseFolderUseIfIdle();
        for (var index = 0; index < tasks.Count; index++)
        {
            Transcript.TrackBackgroundTask(tasks[index], finished: false);
        }

        Changed?.Invoke(this);
    }

    internal void ApplyBackgroundTaskFinished(BackgroundTask task)
    {
        Transcript.TrackBackgroundTask(task, finished: true);
        Changed?.Invoke(this);
    }

    private async Task<McpHub?> ConnectMcpAsync(
        (string Cwd, ChatOptions Options, (ProjectConfiguration Configuration, bool McpAllowed) Turn) scope, CancellationToken token)
    {
        var (cwd, options, turn) = scope;
        if (!turn.McpAllowed || turn.Configuration.Mcp is not { ServerNames.Count: > 0 } configured ||
            turn.Configuration.McpSnapshot is not { } snapshot ||
            !ProjectConfigurations.AllowsMcp(Session.Mode))
        {
            return null;
        }

        var selected = options.DisabledServers.Count == 0
            ? configured : await snapshot.LoadAsync(options.DisabledServers, token);
        if (selected.ServerNames.Count == 0)
        {
            return null;
        }

        var revision = ++_mcpRevision;
        var progress = new Progress<McpServerStatus>(status =>
        {
            if (revision == _mcpRevision && Configuration.McpSnapshot?.Revision == snapshot.Revision)
            {
                _mcpStatuses[status.Name] = status;
                Changed?.Invoke(this);
            }
        });
        var activation = (cwd, Session.Mode, (IProgress<McpServerStatus>)progress);
        return await _configurations.ConnectAsync(selected, activation, token);
    }

    private async ValueTask PublishAsync(SessionEvent message, NativeProposalRetirement retirement)
    {
        if (retirement.Closed && message is not TurnFinished)
            return;
        if (message is BackendEventReceived { Event: PermissionModeApplied applied } mode)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => retirement.Closed
                ? Task.CompletedTask : ApplyProviderModeAsync(mode.TurnId, applied.Mode));
        }

        if (message is BackendEventReceived { Event: ToolStarted { Call.Name: DesktopSessionTools.SubmitLeadPlan } })
        {
            _leadSupervisor?.RecordAttempt();
        }
        ToolImagePresentation? prepared = null;
        IReadOnlyList<AttachmentPreview>? sentFiles = null;
        if (message is BackendEventReceived { Event: ToolCompleted completed })
        {
            var details = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => Transcript.ToolDetails(message.TurnId, completed.CallId));
            if (details is { } tool)
            {
                var preparation = new ChatImagePreparation(_persistence.Images(Access.Metadata.Id));
                prepared = await preparation.PrepareToolAsync(tool, completed, (WorkingDirectory, _runToken));
                if (prepared.Images.Count > 0)
                {
                    var payload = JsonSerializer.Serialize(prepared.Images);
                    var record = new SessionRecord("notice", message.TurnId) { Code = "desktop_tool_images", CallId = completed.CallId, Text = payload };
                    await PersistImageRecordAsync(record);
                }
            }
        }
        else if (message is TurnStarted { IsContinuation: false })
        {
            var files = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => _displayAttachments);
            if (files.Count > 0)
            {
                var payload = JsonSerializer.Serialize(files);
                var record = new SessionRecord("notice", message.TurnId) { Code = "desktop_attachments", Text = payload };
                await PersistImageRecordAsync(record);
            }
        }
        else if (message is BackendEventReceived { Event: BackendNotice { Code: TurnInput.Notice } })
        {
            var state = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => (Files: _sending is null ? [] : _sendingAttachments, Index: Transcript.AdditionalInputCount));
            sentFiles = state.Files;
            if (sentFiles.Count > 0)
            {
                var payload = JsonSerializer.Serialize(sentFiles);
                var index = state.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var record = new SessionRecord("notice", message.TurnId) { Code = "desktop_attachments", CallId = index, Text = payload };
                await PersistImageRecordAsync(record);
            }
        }

        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (retirement.Closed && (message is not TurnFinished || !ReferenceEquals(retirement, _nativeProposalRetirement)))
                return;
            if (message is ApprovalRequested or BackendEventReceived { Event: TextDelta or ToolStarted or ReasoningDelta } or
                TurnFinished { Status: TurnStatus.Completed })
            {
                _receivedOutput = true;
                Transcript.AcceptPrompt();
            }

            if (message is BackendEventReceived { Event: BackendNotice { Code: ClaudeCodeBackend.PlanRestartNotice } })
            {
                _review.RequestRestart();
            }

            if (message is TurnLivenessChanged liveness)
            {
                _status = liveness.State == TurnLiveness.Stalled ? ProjectStatus.Stalled : ProjectStatus.Running;
            }

            if (message is TurnStarted started)
            {
                if (InteractivePlanReview)
                    ProposalReview.NoteTurn(started.TurnId);
                if (started.IsContinuation)
                {
                    Transcript.BeginContinuation(started.TurnId);
                }
                else
                {
                    Transcript.BeginPending(started.TurnId, _displayPrompt, _displayAttachments);
                }

                Transcript.HoldPlanResponse = Session.Profile.Kind == BackendKind.OpenAi && Session.Mode == PermissionMode.Plan;
                _displayAttachments = [];
            }

            if (message is BackendEventReceived { Event: BackendNotice { Code: TurnInput.Notice } sent } && sentFiles is not null)
            {
                Transcript.AddInput(sent.Message, sentFiles);
            }
            else
            {
                Transcript.Publish(message, prepared);
            }
            if (message is ApprovalSettled settled && _chatAutoApproved is { } automatic &&
                automatic.Turn == settled.TurnId && automatic.Call == settled.CallId)
            {
                _chatAutoApproved = null;
                if (settled.Outcome == ApprovalOutcome.Allowed)
                    Transcript.Add("SpeakerNotice", UiText.Format("ChatAutoApprovedNotice", automatic.Tool));
            }
            else if (message is TurnFinished)
            {
                _chatAutoApproved = null;
                if (!InteractivePlanReview && Transcript.ReviewableResponse is { } noninteractive)
                    Transcript.DiscardResponseReview(noninteractive);
            }
            Changed?.Invoke(this);
        });
    }

    private async ValueTask PersistImageRecordAsync(SessionRecord record)
    {
        var binding = Access.CreateBinding();
        await binding.Store.AppendAsync(binding.Metadata.Id, record, CancellationToken.None);
    }

    private async Task ApplyProviderModeAsync(Guid turn, PermissionMode mode)
    {
        if (_approvedMode is not { IsPlanReview: true } selected || selected.TurnId != turn || selected.Mode != mode ||
            Session.Profile.Kind != BackendKind.Claude || mode is not (PermissionMode.Manual or PermissionMode.AcceptEdits))
            return;
        _approvedMode = null;
        await CommitApprovedModeAsync(selected with { Applied = true });
    }

    private async Task CommitApprovedModeAsync(ApprovedModeChange change)
    {
        if (!change.MatchesRuntime(Session) || !IsWritable)
            return;
        await Access.EnsureWritableAsync(CancellationToken.None);
        if (!change.MatchesRuntime(Session) || !IsWritable)
            return;
        if (change.Applied)
        {
            Session = Session with { Mode = change.Mode };
            Changed?.Invoke(this);
        }
        SavedSession persisted;
        try
        {
            persisted = PersistApprovedMode is { } save ? await save(change) : change.Apply(Session);
        }
        catch
        {
            if (change.Applied && IsWritable && change.MatchesSelection(Session))
            {
                Session = Session with { NextMode = change.Mode, SelectionRevision = change.SelectionRevision };
                Changed?.Invoke(this);
            }
            throw;
        }
        if (!change.MatchesRuntime(Session) || !IsWritable)
            return;
        var current = Session;
        var next = change.MatchesSelection(current);
        Session = current with
        {
            Mode = change.Applied ? change.Mode : current.Mode,
            NextProfile = next ? persisted.NextProfile : current.NextProfile,
            NextMode = next ? persisted.NextMode : current.NextMode,
            SelectionRevision = next ? persisted.SelectionRevision : current.SelectionRevision,
        };
        Changed?.Invoke(this);
    }

    private async ValueTask UpdateApprovalAsync(PendingApproval approval, bool added, NativeProposalRetirement retirement)
    {
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (added)
            {
                if (retirement.Closed)
                {
                    approval.Respond(new ApprovalDecision(false));
                    return;
                }
                approval.SelectionAtAdmission = Session;
                if (approval.Call.IsPlanReview && InteractivePlanReview && (ProposalReview.BlocksOutbox ||
                    Session is { Mode: PermissionMode.Plan, Options.Planning: PlanningStyle.ProposalReview }))
                {
                    var key = new ProposalReviewKey(approval.TurnId, approval.Call.Id, Session.Profile);
                    var plan = Presentation.ToolArguments.Parse(approval.Call.ArgumentsJson)?.Text("plan") ?? approval.Call.ArgumentsJson;
                    ProposalReview.Present(key, plan);
                    var admit = approval.CanRespond;
                    approval.CanRespond = decision => admit?.Invoke(decision) != false &&
                        (!decision.Allowed || decision.ApprovedMode is not null && ProposalReview.CanApprove(key));
                }
                _approvals.Add(approval);
            }
            else
            {
                _approvals.Remove(approval);
                if (!retirement.Closed && approval.Decision is { } decision)
                {
                    if (approval.Call.IsPlanReview && decision.Allowed && ProposalReview.CanApprove(new ProposalReviewKey(approval.TurnId, approval.Call.Id, Session.Profile)))
                    {
                        ProposalReview.Discard();
                        _awaitingRevisedPlan = null;
                    }
                    _review.Record(approval.Call, decision);
                    if (decision.Allowed && decision.ApprovedMode is { } mode && approval.SelectionAtAdmission is { } expected)
                        _approvedMode = new ApprovedModeChange(approval.TurnId, mode, expected) { IsPlanReview = approval.Call.IsPlanReview };
                    else if (approval.Call.IsPlanReview)
                        _approvedMode = null;
                }
            }

            Changed?.Invoke(this);
        });
    }
}
