using Parley.Core;
using Parley.Core.Mcp;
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
    private SessionAccess _access;
    private AgentSession? _agent;
    private Task? _run;
    private CancellationTokenSource? _turnCancellation;
    private bool _busy;
    private bool _ownershipLost;
    private ProjectStatus _status = ProjectStatus.Idle;
    private bool? _allowMcp;
    private int _mcpRevision;

    internal event Action<ProjectChat>? Changed;

    internal string Root { get; }
    internal string WorkingDirectory => _access.Metadata.WorkingDirectory;
    internal bool HasWorktree => ChatPersistence.HasWorktree(_access.Metadata);
    internal bool WorktreeAvailable { get; private set; }
    internal bool CanSend => IsWritable && (!HasWorktree || WorktreeAvailable);
    internal SavedSession Session { get; private set; }
    internal string? Draft { get; set; }
    internal ChatTranscript Transcript { get; private set; } = new();
    internal PendingApproval? Approval => _approvals.Count == 0 ? null : _approvals[0];
    internal bool IsRunning => _busy;
    internal bool IsWritable => _access.IsWritable && !_ownershipLost;
    internal bool CanTakeOver => _access.ActiveLease is { } lease && lease.SessionId == Session.Id && !IsWritable;
    internal SessionLeaseInfo? BlockingLease => IsWritable ? null : _access.ActiveLease;
    internal ProjectStatus Status => Approval is null ? _status : ProjectStatus.NeedsInput;
    internal ProjectConfiguration Configuration { get; }
    internal IReadOnlyDictionary<string, McpServerStatus> McpStatuses => _mcpStatuses;
    internal bool NeedsMcpConsent => _allowMcp is null && Configuration.Servers.Count > 0 &&
        ProjectConfigurations.AllowsMcp(Session.Mode);

    internal ValueTask EnsureWritableAsync(CancellationToken token) => _access.EnsureWritableAsync(token);

    internal ProjectChat(
        (string Root, SavedSession Session, ChatPersistence Persistence) project,
        SessionAccess access,
        (Func<BackendProfile, IAgentBackend> Backend, ProjectConfigurations Service, ProjectConfiguration Configuration) runtime)
    {
        Root = project.Root;
        Session = project.Session;
        _persistence = project.Persistence;
        _access = access;
        _backend = runtime.Backend;
        _configurations = runtime.Service;
        Configuration = runtime.Configuration;
    }

    internal void SetMcpConsent(bool allowed) => _allowMcp = allowed;

    internal async Task<bool> RefreshWorktreeAsync(CancellationToken token)
    {
        if (!HasWorktree)
        {
            return false;
        }

        WorktreeAvailable = await _persistence.VerifyWorktreeAsync(_access.Metadata, token);
        Changed?.Invoke(this);
        return WorktreeAvailable;
    }

    internal async Task RemoveWorktreeAsync(CancellationToken token)
    {
        if (IsRunning || !IsWritable || !HasWorktree)
        {
            return;
        }

        using var gate = _persistence.LockWorktree(_access.Metadata);
        await _access.EnsureWritableAsync(token);
        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

        try
        {
            await _persistence.RemoveWorktreeAsync(_access.Metadata, token);
        }
        finally
        {
            await RefreshWorktreeAsync(token);
        }
    }

    internal async Task RefreshHistoryAsync(CancellationToken token)
    {
        var entries = _access.ReadHistoryAsync(Transcript.HistoryPosition, token);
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

        Changed?.Invoke(this);
    }

    internal void SetMode(PermissionMode mode)
    {
        if (!IsRunning && CanSend && (mode is PermissionMode.Manual or PermissionMode.AcceptEdits or PermissionMode.Plan ||
                                      mode == PermissionMode.BypassPermissions && WorktreeAvailable))
        {
            Session = Session with { Mode = mode };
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
        if (!CanSend || IsRunning || string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        _busy = true;
        _status = ProjectStatus.Running;
        _turnCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Changed?.Invoke(this);
        _run = RunAsync(prompt, autoMerge, _turnCancellation.Token);
        return true;
    }

    internal async Task TakeoverAsync(CancellationToken token)
    {
        if (IsRunning || !CanTakeOver || _access.ActiveLease is not { } expected)
        {
            return;
        }

        if (_agent is not null)
        {
            await _agent.DisposeAsync();
            _agent = null;
        }

        var acquired = await _persistence.TakeoverAsync(expected, token);
        await _access.DisposeAsync();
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
        await _access.DisposeAsync();
        if (_ownershipLost)
        {
            Transcript = new ChatTranscript();
        }

        _access = acquired;
        _ownershipLost = false;
        _status = ProjectStatus.Idle;
        await RefreshWorktreeAsync(token);
        await RefreshHistoryAsync(token);
    }

    internal void Cancel(bool force)
    {
        var requested = force ? _agent?.ForceStopTurn() : _agent?.CancelTurn();
        if (requested != true)
        {
            _turnCancellation?.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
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
            await _access.DisposeAsync();
        }
    }

    private async Task RunAsync(string prompt, WorktreeAutoMerge? autoMerge, CancellationToken token)
    {
        try
        {
            await _access.EnsureWritableAsync(token);
            var session = (Session.Id, WorkingDirectory);
            var before = autoMerge is null ? null : await autoMerge.CaptureAsync(Root, session, token);
            var status = await RunTurnAsync(prompt, token);
            _status = status switch
            {
                TurnStatus.RateLimited => ProjectStatus.RateLimited,
                TurnStatus.Failed or TurnStatus.TimedOut => ProjectStatus.Error,
                _ => ProjectStatus.Idle
            };
            if (autoMerge is not null)
            {
                await autoMerge.CompleteAsync(Root, (session, before, status), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _status = ProjectStatus.Idle;
        }
        catch (SessionOwnershipException)
        {
            _ownershipLost = true;
            _status = ProjectStatus.Error;
            Transcript.Add("SpeakerError", UiText.Get("LeaseLost"));
        }
        catch (AgentBackendException error)
        {
            _status = ProjectStatus.Error;
            Transcript.Add("SpeakerError", ChatTranscript.ErrorMessage(error.Code));
        }
        catch (Exception)
        {
            _status = ProjectStatus.Error;
            Transcript.Add("SpeakerError", UiText.Get("TurnFailed"));
            try
            {
                await _access.EnsureWritableAsync(token);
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
            if (HasWorktree && WorktreeAvailable && !Directory.Exists(WorkingDirectory))
            {
                WorktreeAvailable = false;
            }

            _turnCancellation?.Dispose();
            _turnCancellation = null;
            _busy = false;
            Changed?.Invoke(this);
        }
    }

    private async Task<TurnStatus> RunTurnAsync(string prompt, CancellationToken token)
    {
        using var worktree = HasWorktree ? _persistence.LockWorktree(_access.Metadata) : null;
        await VerifyWorkingDirectoryAsync(token);
        var context = _access.Metadata.CreateContext() with { BackendSessionId = Transcript.BackendSessionId };
        await using var mcp = await ConnectMcpAsync(context.WorkingDirectory, token);
        var builtIn = new DesktopSessionTools();
        var configuration = (_access.Metadata.Capabilities, mcp);
        var tools = new ConfiguredSessionTools(builtIn, Configuration.Skills, configuration);
        var registry = new ToolRegistry(tools);
        var bypass = Session.Mode == PermissionMode.BypassPermissions;
        var policy = new SessionToolPolicy(_access, registry, tools) { UseLegacyPermissionModes = bypass };
        if (_agent is null)
        {
            var host = new ChatHost(PublishAsync, UpdateApprovalAsync);
            var backend = _backend(Session.Profile);
            _agent = new AgentSession(backend, host, _access.CreateBinding());
        }

        if (bypass)
        {
            await VerifyWorkingDirectoryAsync(token);
        }

        var request = new TurnRequest(prompt, context, Session.Mode) { ToolPolicy = policy, Execution = Execution };
        Transcript.Add("SpeakerUser", prompt);
        Changed?.Invoke(this);
        var finished = await _agent.RunTurnAsync(request, token);
        await _access.EnsureWritableAsync(token);
        var saved = _access.ReadHistoryAsync(Transcript.HistoryPosition, token);
        await foreach (var entry in saved)
        {
            Transcript.Advance(entry);
        }

        return finished.Status;
    }

    private async Task VerifyWorkingDirectoryAsync(CancellationToken token)
    {
        if ((HasWorktree && !await RefreshWorktreeAsync(token)) ||
            Session.Mode == PermissionMode.BypassPermissions && !WorktreeAvailable)
        {
            throw new AgentBackendException("worktree_unavailable", "The saved session worktree could not be verified.");
        }
    }

    private async Task<McpHub?> ConnectMcpAsync(string cwd, CancellationToken token)
    {
        if (_allowMcp != true || Configuration.Mcp is not { ServerNames.Count: > 0 } configuration ||
            !ProjectConfigurations.AllowsMcp(Session.Mode))
        {
            return null;
        }

        var revision = ++_mcpRevision;
        var progress = new Progress<McpServerStatus>(status =>
        {
            if (revision == _mcpRevision)
            {
                _mcpStatuses[status.Name] = status;
                Changed?.Invoke(this);
            }
        });
        var scope = (cwd, Session.Mode, (IProgress<McpServerStatus>)progress);
        return await _configurations.ConnectAsync(configuration, scope, token);
    }

    private async ValueTask PublishAsync(SessionEvent message)
    {
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (message is TurnLivenessChanged liveness)
            {
                _status = liveness.State == TurnLiveness.Stalled ? ProjectStatus.Stalled : ProjectStatus.Running;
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
            }

            Changed?.Invoke(this);
        });
    }
}
