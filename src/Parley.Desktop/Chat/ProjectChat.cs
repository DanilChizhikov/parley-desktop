using Parley.Core;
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
    private SessionAccess _access;
    private AgentSession? _agent;
    private Task? _run;
    private CancellationTokenSource? _turnCancellation;
    private bool _busy;
    private bool _ownershipLost;
    private ProjectStatus _status = ProjectStatus.Idle;

    internal event Action<ProjectChat>? Changed;

    internal string Root { get; }
    internal SavedSession Session { get; private set; }
    internal string? Draft { get; set; }
    internal ChatTranscript Transcript { get; private set; } = new();
    internal PendingApproval? Approval => _approvals.Count == 0 ? null : _approvals[0];
    internal bool IsRunning => _busy;
    internal bool IsWritable => _access.IsWritable && !_ownershipLost;
    internal bool CanTakeOver => _access.ActiveLease is { } lease && lease.SessionId == Session.Id && !IsWritable;
    internal SessionLeaseInfo? BlockingLease => IsWritable ? null : _access.ActiveLease;
    internal ProjectStatus Status => Approval is null ? _status : ProjectStatus.NeedsInput;

    internal ProjectChat(
        (string Root, SavedSession Session, ChatPersistence Persistence) project,
        SessionAccess access,
        Func<BackendProfile, IAgentBackend> backend)
    {
        Root = project.Root;
        Session = project.Session;
        _persistence = project.Persistence;
        _access = access;
        _backend = backend;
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
        if (!IsRunning && IsWritable && mode is PermissionMode.Manual or PermissionMode.AcceptEdits or PermissionMode.Plan)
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

    internal bool Start(string prompt, CancellationToken token)
    {
        if (!IsWritable || IsRunning || string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        _busy = true;
        _status = ProjectStatus.Running;
        _turnCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Changed?.Invoke(this);
        _run = RunAsync(prompt, _turnCancellation.Token);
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
        if (IsRunning || IsWritable)
        {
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

    private async Task RunAsync(string prompt, CancellationToken token)
    {
        try
        {
            await _access.EnsureWritableAsync(token);
            var tools = new DesktopSessionTools();
            var registry = new ToolRegistry(tools);
            var policy = new SessionToolPolicy(_access, registry, tools);
            if (_agent is null)
            {
                var host = new ChatHost(PublishAsync, UpdateApprovalAsync);
                var backend = _backend(Session.Profile);
                _agent = new AgentSession(backend, host, _access.CreateBinding());
            }

            var context = _access.Metadata.CreateContext() with { BackendSessionId = Transcript.BackendSessionId };
            var request = new TurnRequest(prompt, context, Session.Mode) { ToolPolicy = policy, Execution = Execution };
            Transcript.Add("SpeakerUser", prompt);
            Changed?.Invoke(this);
            var finished = await _agent.RunTurnAsync(request, token);
            _status = finished.Status switch
            {
                TurnStatus.RateLimited => ProjectStatus.RateLimited,
                TurnStatus.Failed or TurnStatus.TimedOut => ProjectStatus.Error,
                _ => ProjectStatus.Idle
            };
            await _access.EnsureWritableAsync(token);
            var saved = _access.ReadHistoryAsync(Transcript.HistoryPosition, token);
            await foreach (var entry in saved)
            {
                Transcript.Advance(entry);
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
            _turnCancellation?.Dispose();
            _turnCancellation = null;
            _busy = false;
            Changed?.Invoke(this);
        }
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
