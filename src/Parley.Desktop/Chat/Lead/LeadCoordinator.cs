using System.Text.Json;
using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Lead;

internal sealed class LeadCoordinator
{
    private const int MaxRevisions = 3;
    private const int ParallelLimit = 4;
    private readonly Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>> _supervise;
    private readonly Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>> _execute;
    private readonly Func<LeadSnapshot, Task> _publish;
    private readonly Func<CancellationToken, Task<IDisposable>> _acquire;
    private readonly CancellationToken _token;
    private readonly HashSet<Guid> _running = [];
    private readonly HashSet<Task> _operations = [];
    private Task _publishTail = Task.CompletedTask;
    private Task _planTail = Task.CompletedTask;
    private Task? _pauseTail;
    private TaskCompletionSource? _workersDrained;
    private int _pendingSupervisors;
    private CancellationTokenSource? _dispatch;
    private readonly string? _workingDirectory;
    private bool _persistenceFailed;

    internal LeadSnapshot Snapshot { get; private set; }
    internal void UpdateGeneration(Guid generation) => Snapshot = Snapshot with { Generation = generation };
    internal bool IsExecuting(Guid task) => _running.Contains(task);
    internal bool HasActiveTasks => _running.Count > 0;
    internal CancellationToken DispatchToken => _dispatch?.Token ?? new CancellationToken(canceled: true);
    internal bool CanDetach => !Snapshot.Enabled && (_persistenceFailed || Snapshot.PausedCleanly) &&
        _operations.All(operation => operation.IsCompleted) && (_pauseTail is null || _pauseTail.IsCompleted);

    internal LeadCoordinator(LeadSnapshot snapshot,
        (Func<(LeadRequestEntry Request, IReadOnlyList<LeadTaskEntry> Existing), CancellationToken, Task<LeadSupervisorReport>> Supervise,
        Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>> Execute,
        Func<LeadSnapshot, Task> Publish, Func<CancellationToken, Task<IDisposable>> Acquire) services, CancellationToken token, string? workingDirectory = null)
    {
        Snapshot = snapshot;
        _supervise = services.Supervise;
        _execute = services.Execute;
        _publish = services.Publish;
        _acquire = services.Acquire;
        _token = token;
        _workingDirectory = workingDirectory;
        _dispatch = snapshot.Enabled ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
    }

    internal void Configure(LeadSettings settings)
    {
        if (_pauseTail is { IsCompleted: false })
        {
            return;
        }
        _pauseTail = null;
        if (_dispatch is null)
        {
            _dispatch = CancellationTokenSource.CreateLinkedTokenSource(_token);
        }
        _persistenceFailed = false;
        Snapshot = Snapshot with { Settings = settings, Enabled = true, PausedCleanly = false };
        Publish();
        Pump();
    }

    internal Task StopAsync()
    {
        if (Snapshot.Enabled)
        {
            Snapshot = Snapshot with { Enabled = false, PausedCleanly = false };
            CancelDispatch();
            Publish();
        }
        return _pauseTail ??= FinishPauseAsync();
    }

    private async Task FinishPauseAsync()
    {
        await WaitOperationsAsync();
        if (!_persistenceFailed && !Snapshot.Enabled)
        {
            Snapshot = Snapshot with { PausedCleanly = true };
            Publish();
            await WaitOperationsAsync();
        }
    }

    internal void Submit(string prompt, PermissionMode mode = PermissionMode.Manual, BackendProfile? supervisor = null)
    {
        if (!Snapshot.Enabled || _token.IsCancellationRequested)
        {
            return;
        }
        var request = new LeadRequestEntry(Guid.NewGuid(), prompt)
        {
            NativeTurn = true, Mode = mode, Supervisor = supervisor ?? Snapshot.Settings.Supervisor
        };
        Snapshot = Snapshot with { Requests = [.. Snapshot.Requests, request] };
        Publish();
        EnqueuePlan(request);
    }

    internal void Retry(Guid id, string feedback, PermissionMode? mode = null, BackendProfile? supervisor = null)
    {
        if (!Snapshot.Enabled || _token.IsCancellationRequested)
        {
            return;
        }
        var row = Snapshot.Tasks.FirstOrDefault(item => item.Id == id && item.Status == LeadTaskStatus.Blocked);
        if (row is not null && row.Revisions < MaxRevisions)
        {
            QueueRevision(row, feedback);
            Pump();
            return;
        }
        var request = Snapshot.Requests.FirstOrDefault(item => item.Id == id && !item.Planning && item.Error is not null);
        if (request is not null && mode.HasValue && supervisor is not null)
        {
            request = request with { Planning = true, Error = null, NativeTurn = true, Supervisor = supervisor, Mode = mode.Value };
            ChangeRequest(request);
            EnqueuePlan(request);
        }
    }

    internal async Task WaitAsync()
    {
        await WaitOperationsAsync();
        if (_pauseTail is { } pause)
        {
            await pause;
        }
    }

    private async Task WaitOperationsAsync()
    {
        while (_operations.Count > 0)
        {
            var current = _operations.ToArray();
            await Task.WhenAll(current);
            _operations.RemoveWhere(operation => operation.IsCompleted);
        }
    }

    private void EnqueuePlan(LeadRequestEntry request)
    {
        _pendingSupervisors++;
        _planTail = PlanAsync(request, _planTail);
        Track(_planTail);
    }

    private void CancelDispatch()
    {
        var dispatch = _dispatch;
        _dispatch = null;
        dispatch?.Cancel();
        dispatch?.Dispose();
    }

    private async Task PlanAsync(LeadRequestEntry request, Task previous)
    {
        try
        {
            await previous;
            await _publishTail;
            if (_persistenceFailed || !Snapshot.Enabled)
            {
                ChangeRequest(request with { Planning = false, Error = "Lead was stopped before planning began." });
                return;
            }
            if (_running.Count > 0)
            {
                _workersDrained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await _workersDrained.Task;
            }
            await _publishTail;
            if (_persistenceFailed || !Snapshot.Enabled)
            {
                ChangeRequest(request with { Planning = false, Error = "Lead was stopped before the parent turn began." });
                return;
            }
            var existing = Snapshot.Tasks;
            var response = await _supervise((request, existing), _token);
            if (_token.IsCancellationRequested)
            {
                ChangeRequest(request with { Planning = false, Error = "Planning was interrupted. Retry from the ledger." });
                return;
            }
            if (response.Error is { } error)
            {
                ChangeRequest(request with { Planning = false, Error = error });
                return;
            }
            if (response.Status != TurnStatus.Completed)
            {
                ChangeRequest(request with { Planning = false, Error = $"Lead turn ended: {response.Status}. Inspect the chat and retry." });
                return;
            }
            if (response.Plan is { Count: > 0 } plan)
            {
                Snapshot = Snapshot with { Tasks = [.. Snapshot.Tasks, .. plan] };
            }
            ChangeRequest(request with { Planning = false, Direct = response.Plan is null });
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
            ChangeRequest(request with { Planning = false, Error = "Planning was interrupted. Retry from the ledger." });
        }
        catch (Exception error)
        {
            ChangeRequest(request with { Planning = false, Error = ErrorText(error) });
        }
        finally
        {
            _pendingSupervisors--;
            Pump();
        }
    }

    private void Pump()
    {
        if (!Snapshot.Enabled || _token.IsCancellationRequested || _pendingSupervisors > 0)
        {
            return;
        }

        var rows = Snapshot.Tasks.ToArray();
        for (var i = 0; i < rows.Length && _running.Count < ParallelLimit && Snapshot.Enabled && _dispatch is not null; i++)
        {
            var row = Current(rows[i].Id);
            if (row.Status is not (LeadTaskStatus.Queued or LeadTaskStatus.Review) || _running.Contains(row.Id) ||
                !row.Dependencies.All(id => Snapshot.Tasks.Any(dependency => dependency.Id == id &&
                    dependency.Status == LeadTaskStatus.Accepted)) ||
                Snapshot.Tasks.Any(other => _running.Contains(other.Id) && LeadPlan.Conflicts(row, other, _workingDirectory)))
            {
                continue;
            }
            var profile = row.Worker ?? Snapshot.Settings.Worker;
            var reviewOnly = row.Status == LeadTaskStatus.Review;
            row = row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Running, Worker = profile };
            var dispatch = _dispatch.Token;
            _running.Add(row.Id);
            ChangeTask(row);
            Track(ExecuteAsync(row, profile, reviewOnly, dispatch));
        }
    }

    private async Task ExecuteAsync(LeadTaskEntry row, Parley.Desktop.Workspace.BackendProfile profile, bool reviewOnly, CancellationToken dispatch)
    {
        var dispatched = false;
        try
        {
            await _publishTail;
            if (!Snapshot.Enabled || _persistenceFailed || dispatch.IsCancellationRequested)
            {
                ChangeTask(row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Queued });
                return;
            }

            using var lease = await _acquire(dispatch);
            if (!Snapshot.Enabled || _persistenceFailed || dispatch.IsCancellationRequested)
            {
                ChangeTask(row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Queued });
                return;
            }

            if (!reviewOnly)
            {
                dispatched = true;
                var dependencies = Snapshot.Tasks.Where(item => row.Dependencies.Contains(item.Id)).ToArray();
                var prompt = LeadPrompts.Worker(row, dependencies);
                var call = new LeadWorkerCall(row, profile, prompt, false, row.AgentId, lease);
                var report = await _execute(call, id => ChangeTask(Current(row.Id) with { AgentId = id }), _token);
                row = Current(row.Id) with { Result = report.Text, Context = report.Context,
                    ContextRetired = report.Context is null or > 70, AgentId = report.Agent };
                if (report.Status != TurnStatus.Completed)
                {
                    ChangeTask(row with { Status = LeadTaskStatus.Blocked, Feedback = $"Worker ended: {report.Status}. Inspect the report and retry." });
                    return;
                }
                row = row with { Status = LeadTaskStatus.Review, Feedback = null };
                ChangeTask(row);
                if (!Snapshot.Enabled || _token.IsCancellationRequested)
                {
                    ChangeTask(row with { Status = LeadTaskStatus.Review, Feedback = "Stopped before independent review. Enable Lead Agent to continue." });
                    return;
                }
            }

            await _publishTail;
            if (!Snapshot.Enabled || _persistenceFailed)
            {
                return;
            }
            dispatched = true;
            var reviewPrompt = LeadPrompts.Review(row);
            var reviewCall = new LeadWorkerCall(row, profile, reviewPrompt, true, null, lease);
            var review = await _execute(reviewCall, id => ChangeTask(Current(row.Id) with { ReviewerId = id }), _token);
            row = Current(row.Id);
            if (review.Status != TurnStatus.Completed)
            {
                ChangeTask(row with { Status = LeadTaskStatus.Blocked, Feedback = $"Independent review ended: {review.Status}. Retry after inspecting the report." });
                return;
            }
            var decision = LeadReview.Parse(review.Text);
            if (decision.Decision == "accepted")
            {
                ChangeTask(row with { Status = LeadTaskStatus.Accepted, Feedback = decision.Feedback });
            }
            else if (decision.Decision == "revise" && row.Revisions < MaxRevisions)
            {
                QueueRevision(row, decision.Feedback);
            }
            else
            {
                ChangeTask(row with { Status = LeadTaskStatus.Blocked, Feedback = decision.Feedback });
            }
        }
        catch (OperationCanceledException) when (!dispatched && dispatch.IsCancellationRequested && !_token.IsCancellationRequested)
        {
            ChangeTask(Current(row.Id) with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Queued });
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
            ChangeTask(Current(row.Id) with { Status = LeadTaskStatus.Blocked, Feedback = "Execution interrupted." });
        }
        catch (Exception error)
        {
            ChangeTask(Current(row.Id) with { Status = LeadTaskStatus.Blocked, Feedback = ErrorText(error) });
        }
        finally
        {
            _running.Remove(row.Id);
            if (_running.Count == 0 && _workersDrained is { } drained)
            {
                _workersDrained = null;
                drained.TrySetResult();
            }
            Pump();
        }
    }

    private void QueueRevision(LeadTaskEntry row, string feedback)
    {
        var retire = row.ContextRetired && row.AgentId is { };
        var retired = retire ? row.RetiredAgents.Append(row.AgentId!.Value).ToArray() : row.RetiredAgents;
        ChangeTask(row with { Status = LeadTaskStatus.Queued, Revisions = row.Revisions + 1, Feedback = feedback,
            AgentId = retire ? null : row.AgentId, Context = retire ? null : row.Context, RetiredAgents = retired,
            ReviewerId = null, ContextRetired = retire ? false : row.ContextRetired });
    }

    private LeadTaskEntry Current(Guid id) => Snapshot.Tasks.First(row => row.Id == id);

    private void ChangeTask(LeadTaskEntry row)
    {
        Snapshot = Snapshot with { Tasks = Snapshot.Tasks.Select(item => item.Id == row.Id ? row : item).ToArray() };
        Publish();
    }

    private void ChangeRequest(LeadRequestEntry request)
    {
        Snapshot = Snapshot with { Requests = Snapshot.Requests.Select(item => item.Id == request.Id ? request : item).ToArray() };
        Publish();
    }

    private void Publish()
    {
        var snapshot = Snapshot;
        _publishTail = PublishAfterAsync(_publishTail, snapshot);
        Track(_publishTail);
    }

    private async Task PublishAfterAsync(Task previous, LeadSnapshot snapshot)
    {
        await previous;
        if (_persistenceFailed)
        {
            return;
        }

        try
        {
            await _publish(snapshot);
        }
        catch (Exception)
        {
            _persistenceFailed = true;
            CancelDispatch();
            Snapshot = Snapshot with { Enabled = false };
        }
    }

    private void Track(Task task)
    {
        _operations.RemoveWhere(operation => operation.IsCompletedSuccessfully);
        _operations.Add(task);
    }

    private static string ErrorText(Exception error) => error is InvalidDataException or JsonException
        ? "The provider returned invalid structured output. Retry from the ledger."
        : error is AgentBackendException backend ? backend.Code : "The lead operation failed. Inspect the session and retry.";
}
