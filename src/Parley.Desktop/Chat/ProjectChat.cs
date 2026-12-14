using Parley.Core;
using Parley.Core.Mcp;
using Parley.Core.Skills;
using Parley.Desktop.Configuration;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ProjectChat : IAsyncDisposable
{

    private static readonly TurnExecutionOptions Execution = new()
    {
        Deadline = TimeSpan.FromMinutes(5),
        ToolDeadline = TimeSpan.FromSeconds(30)
    };

    private readonly ChatPersistence _persistence;
    private readonly Func<BackendProfile, IAgentBackend> _backend;
    private readonly List<PendingApproval> _approvals = [];
    private readonly ProjectConfigurations _configurations;
    private readonly Dictionary<string, McpServerStatus> _mcpStatuses = new(StringComparer.Ordinal);
    private readonly Queue<(ChatSubmission Submission, WorktreeAutoMerge? AutoMerge)> _queue = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<ChatDelegation> _delegation = new();
    private SessionAccess? _access;
    private SessionAccess Access => _access ?? throw new InvalidOperationException("The chat is still a draft.");
    private SessionAccess? _previewOwner;
    private AgentSession? _agent;
    private Launch.ClaudeStreamFacts? _facts;
    private string? _launchFingerprint;
    private Task? _run;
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
    private PermissionMode? _approvedMode;
    private bool _interruptionShown;
    private bool _delegatedExecution;
    private bool _awaitingDelegationReview;
    private TurnStatus _lastTurnStatus;

    internal event Action<ProjectChat>? Changed;

    internal string Root { get; }
    internal string WorkingDirectory => _access?.Metadata.WorkingDirectory ?? Root;
    internal string? DraftBase { get; set; }
    internal bool IsDraft => Session.DraftWorktree.HasValue;
    internal bool HasWorktree => !IsDraft && ChatPersistence.HasWorktree(Access.Metadata);
    internal SessionWorktree Worktree => new(Session.Id, WorkingDirectory, Session.WorktreeBranch);
    internal TurnStatus LastTurnStatus => _lastTurnStatus;
    internal bool WorktreeAvailable { get; private set; }
    internal bool CanSend => IsWritable && (!HasWorktree || WorktreeAvailable);
    internal bool CanCompose => CanSend && !_delegatedExecution;
    internal SavedSession Session { get; private set; }
    internal RolePreset? Role => Session.RolePreset ?? RolePresetCatalog.BuiltIn(Session.Role);
    internal string? Draft { get; set; }
    internal ChatTranscript Transcript { get; private set; } = new();
    internal PendingApproval? Approval => _approvals.Count == 0 ? null : _approvals[0];
    internal bool IsRunning => _busy;
    internal bool IsWritable => IsDraft || Access.IsWritable && !_ownershipLost;
    internal bool CanTakeOver => !IsDraft && Access.ActiveLease is { } lease && lease.SessionId == Session.ActiveRuntime && !IsWritable;
    internal SessionLeaseInfo? BlockingLease => IsWritable ? null : Access.ActiveLease;
    internal ProjectStatus Status => Approval is not null || _awaitingDelegationReview ? ProjectStatus.NeedsInput : _status;
    internal ProjectConfiguration Configuration { get; private set; }
    internal IReadOnlyDictionary<string, McpServerStatus> McpStatuses => _mcpStatuses;
    internal int QueuedCount => _queue.Count;
    internal Func<SavedSession, CancellationToken, Task>? Persist { get; set; }
    internal Func<IReadOnlySet<Guid>, CancellationToken, Task<IReadOnlyList<QueuedAutoSkill>>>? PersistAutoSkillConsumption { get; set; }
    internal Func<PermissionMode, Task>? PersistApprovedMode { get; set; }
    internal Action<ChatSubmission>? RestoreDraft { get; set; }
    internal Func<string?>? ReadProjectInstructions { get; set; }
    internal Func<IReadOnlyList<ToolAllowRule>>? ReadAllowRules { get; set; }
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

    internal void RefreshSkills(SkillCatalog skills)
    {
        Configuration = Configuration with { Skills = skills };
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
        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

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
                Transcript.Restore(entry);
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
            Transcript.Restore(entry);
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

    internal void SetSelection(BackendProfile profile, PermissionMode mode)
    {
        if (CanSend)
        {
            Session = Session with { NextProfile = profile, NextMode = mode };
            Changed?.Invoke(this);
        }
    }

    internal async Task ReloadProfileAsync(BackendProfile profile)
    {
        if (IsRunning || Session.Profile == profile)
        {
            return;
        }

        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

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

        Session = updated;
        Changed?.Invoke(this);
    }

    internal bool Start(ChatSubmission submission, CancellationToken token, WorktreeAutoMerge? autoMerge = null) =>
        CanCompose && StartCore(submission, token, autoMerge);

    internal async Task<DelegationResult> ExecuteDelegatedAsync(string prompt, CancellationToken token)
    {
        if (IsRunning || !CanCompose)
        {
            return new DelegationResult(TurnStatus.Failed, string.Empty);
        }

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

    private bool StartCore(ChatSubmission submission, CancellationToken token, WorktreeAutoMerge? autoMerge)
    {
        if (IsDraft || !CanSend || _disposing || string.IsNullOrWhiteSpace(submission.Prompt) && submission.Attachments.Count == 0)
        {
            return false;
        }

        submission = submission with { ProjectInstructions = ReadProjectInstructions?.Invoke() };
        if (IsRunning)
        {
            _queue.Enqueue((submission, autoMerge));
            Changed?.Invoke(this);
            return true;
        }

        _busy = true;
        _status = ProjectStatus.Running;
        Changed?.Invoke(this);
        _run = DrainAsync((submission, autoMerge), token);
        return true;
    }

    internal async Task TakeoverAsync(CancellationToken token)
    {
        if (IsRunning || !CanTakeOver || Access.ActiveLease is not { } expected)
        {
            return;
        }

        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

        var acquired = await _persistence.TakeoverAsync(expected, token);
        await Access.DisposeAsync();
        _access = acquired;
        _ownershipLost = false;
        _status = ProjectStatus.Idle;
        await RefreshHistoryAsync(token);
    }

    internal async Task ReconnectAsync(CancellationToken token)
    {
        if (IsRunning)
        {
            return;
        }

        if (IsWritable)
        {
            await RefreshWorktreeAsync(token);
            return;
        }

        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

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
        var requested = force ? _agent?.ForceStopTurn() : _agent?.CancelTurn();
        if (requested != true)
        {
            _turnCancellation?.Cancel();
        }
    }

    internal void ClearQueue()
    {
        _queue.Clear();
        Changed?.Invoke(this);
    }

    public async ValueTask DisposeAsync()
    {
        _disposing = true;
        _queue.Clear();
        try
        {
            Cancel(true);
            if (_run is not null)
            {
                await _run;
            }

            if (_agent is not null)
            {
                await _agent.DisposeAsync();
            }
        }
        finally
        {
            if (_access is not null)
            {
                await _access.DisposeAsync();
            }
            if (_previewOwner is { } owner)
            {
                await owner.DisposeAsync();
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
            await RunAsync(next.Submission, next.AutoMerge, turn.Token);
            _turnCancellation = null;
        }
        while (!_disposing && !token.IsCancellationRequested && CanSend && _queue.TryDequeue(out next));

        _queue.Clear();
        _busy = false;
        Changed?.Invoke(this);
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
                token.ThrowIfCancellationRequested();
                status = await RunProviderTurnAsync(next, autoMerge, token);
                _lastTurnStatus = status;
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
            if (next == submission && status is (TurnStatus.Failed or TurnStatus.TimedOut or TurnStatus.RateLimited))
            {
                RestoreDraft?.Invoke(submission);
            }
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
            if (next == submission)
            {
                RestoreDraft?.Invoke(submission);
            }
        }
        catch (Exception)
        {
            _lastTurnStatus = TurnStatus.Failed;
            _status = ProjectStatus.Error;
            Transcript.RecordError(null);
            if (next == submission)
            {
                RestoreDraft?.Invoke(submission);
            }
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
        using var project = HasWorktree ? null : await _persistence.LockProjectTurnAsync(token);
        var session = Worktree;
        WorktreeReview? before;
        TurnStatus status;
        using (HasWorktree ? _persistence.LockWorktree(Access.Metadata, Session.Id) : null)
        {
            await Access.EnsureWritableAsync(token);
            var configuration = (Configuration, _allowMcp == true);
            await ApplySelectionAsync(submission, configuration, token);
            before = autoMerge is null ? null : await autoMerge.CaptureAsync(Root, session, token);
            _approvedMode = null;
            status = await RunTurnAsync(submission, configuration, token);
        }

        if (autoMerge is not null)
        {
            var work = (session, before, status);
            await autoMerge.CompleteAsync(Root, work, token);
        }

        if (status == TurnStatus.Completed && _approvedMode is { } mode && PersistApprovedMode is { } persist)
        {
            await persist(mode);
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
            ? PermissionMode.Manual : submission.Mode;
        var mcpRevision = turn.McpAllowed && ProjectConfigurations.AllowsMcp(mode) &&
            turn.Configuration.Servers.Any(name => !servers.Contains(name, StringComparer.Ordinal))
            ? turn.Configuration.McpSnapshot?.Revision : null;
        var updatedServers = profile.Kind == BackendKind.Codex && Transcript.BackendSessionId is not null &&
            (Session.AppliedMcpRevision != mcpRevision || mcpRevision is not null && !Session.AppliedDisabledServers.SequenceEqual(servers));
        var toolChange = !switching && (updatedSkills || updatedServers);
        if (_agent is not null && (Session.Profile != profile || switching || toolChange))
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

        var selection = Session with { Profile = profile, Mode = mode, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision };
        if (!switching && !toolChange)
        {
            if (Persist is { } save)
            {
                await save(selection, token);
            }

            Session = Session with { Profile = profile, Mode = mode, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision };
            return;
        }

        var target = (profile, previous, skills, Transcript.Context());
        var next = await _persistence.CreateRuntimeAsync(Session, target, token);
        next = next with
        {
            Mode = mode, NextProfile = Session.NextProfile, NextMode = Session.NextMode,
            ToolsChanged = toolChange, AppliedDisabledServers = servers, AppliedMcpRevision = mcpRevision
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
        Session = next with { Options = Session.Options, PendingAutoSkills = Session.PendingAutoSkills };
        await previousAccess.DisposeAsync();
        _loadedRuntimes = next.PreviousRuntimes.Count;
        Transcript.BeginRuntime();
        Transcript.Add("SpeakerNotice", toolChange
            ? UiText.Get("ToolsUpdated") : UiText.Format("ProviderSwitched", profile.DisplayName));
        _mcpStatuses.Clear();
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
        var scope = (context.WorkingDirectory, submission.Options, turn);
        await using var mcp = await ConnectMcpAsync(scope, token);
        var skills = turn.Configuration.Skills;
        var role = Role;
        var targets = role?.AllowedTargets ?? [];
        (Action<ChatDelegation>, IReadOnlyList<string>)? delegation = CanDelegate(targets) ? (QueueDelegation, targets) : null;
        var builtIn = new DesktopSessionTools(delegation);
        var configuration = (Access.Metadata.Capabilities, mcp, submission.Options.DisabledSkills);
        var tools = new ConfiguredSessionTools(builtIn, skills, configuration);
        var registry = new ToolRegistry(tools);
        var bypass = Session.Mode == PermissionMode.BypassPermissions;
        var legacyMode = Session.Mode is PermissionMode.BypassPermissions or PermissionMode.DontAsk or PermissionMode.Auto;
        var policy = new SessionToolPolicy(Access, registry, tools) { UseLegacyPermissionModes = legacyMode };
        var launchArguments = Session.Profile.Kind == BackendKind.Claude && CreateLaunchedBackend is not null
            ? ReadLaunchArguments?.Invoke() ?? [] : null;
        var fingerprint = launchArguments is null ? null : string.Join('\u001f', launchArguments);
        if (_agent is not null && fingerprint != _launchFingerprint)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

        if (_agent is null)
        {
            var host = new ChatHost(PublishAsync, UpdateApprovalAsync, AutomaticallyApprove);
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

        var autoSkills = Session.PendingAutoSkills ?? [];
        var prompt = ChatContext.Compose(submission, Session.PendingContext);
        if (submission.DelegatedContext is { } delegationContext)
        {
            prompt = ChatContext.AppendContext(prompt, delegationContext);
        }

        prompt = PrepareSkills(prompt, (submission, skills), autoSkills);
        if (role is not null)
        {
            prompt = ChatContext.AppendContext(prompt, role.Instructions);
        }
        var images = submission.Attachments.Select(attachment => attachment.Image).OfType<TurnImage>().ToArray();
        var request = new TurnRequest(prompt, context, Session.Mode) { ToolPolicy = policy, Execution = Execution, Images = images };
        _displayPrompt = submission.PresentationPrompt ?? submission.Prompt;
        _displayAttachments = submission.Attachments.Select(file => new AttachmentPreview(file.Name, file.Thumbnail)).ToArray();
        Transcript.ModelLabel = Session.Profile.Model ?? Session.Profile.DisplayName;
        Transcript.Usage.FreeOfCharge = Session.Profile.Kind == BackendKind.OpenAi &&
            BackendProfile.ParseEndpoint(Session.Profile.Endpoint) is { IsLoopback: true };
        var finished = await _agent.RunTurnAsync(request, token);
        if (_facts?.TakeCost() is > 0m and var cost)
        {
            Transcript.Usage.AddCost(finished.TurnId, cost);
        }

        await Access.EnsureWritableAsync(token);
        var presentation = Transcript.Presentation(finished.TurnId);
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

        if (finished.Status == TurnStatus.Completed && (Session.PendingContext is not null || Session.ForkBackendSessionId is not null))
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
        targets.Count > 0 && Session.DelegationDepth < (ReadMaxDelegationHops?.Invoke() ?? 4) && Session.Mode != PermissionMode.Plan;

    private bool AutomaticallyApprove(ToolCall call)
    {
        if (AutomaticallyApproveHandoff(call))
        {
            return true;
        }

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
        if ((HasWorktree && !await RefreshWorktreeAsync(token)) ||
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
            if (available.Contains(name))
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

    private async ValueTask PublishAsync(SessionEvent message)
    {
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (message is TurnLivenessChanged liveness)
            {
                _status = liveness.State == TurnLiveness.Stalled ? ProjectStatus.Stalled : ProjectStatus.Running;
            }

            if (message is TurnStarted started)
            {
                Transcript.BeginTurn(started.TurnId, _displayPrompt);
                Transcript.SetAttachments(started.TurnId, _displayAttachments);
                _displayAttachments = [];
            }

            Transcript.Publish(message);
            Changed?.Invoke(this);
        });
    }

    private async ValueTask UpdateApprovalAsync(PendingApproval approval, bool added)
    {
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (added)
            {
                _approvals.Add(approval);
            }
            else
            {
                _approvals.Remove(approval);
                _approvedMode = approval.ApprovedMode ?? _approvedMode;
            }

            Changed?.Invoke(this);
        });
    }
}
