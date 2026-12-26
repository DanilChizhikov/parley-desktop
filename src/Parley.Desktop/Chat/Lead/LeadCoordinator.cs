using System.Text.Json;
using Parley.Core;

namespace Parley.Desktop.Chat.Lead;

internal sealed class LeadCoordinator
{
    private const int MaxRevisions = 3;
    private const int ParallelLimit = 4;
    private readonly Func<string, CancellationToken, Task<string>> _plan;
    private readonly Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>> _execute;
    private readonly Func<LeadSnapshot, Task> _publish;
    private readonly Func<CancellationToken, Task<IDisposable>> _acquire;
    private readonly CancellationToken _token;
    private readonly HashSet<Guid> _running = [];
    private readonly HashSet<Task> _operations = [];
    private Task _publishTail = Task.CompletedTask;
    private bool _persistenceFailed;

    internal LeadSnapshot Snapshot { get; private set; }
    internal bool IsExecuting(Guid task) => _running.Contains(task);
    internal bool HasActiveTasks => _running.Count > 0;

    internal LeadCoordinator(LeadSnapshot snapshot,
        (Func<string, CancellationToken, Task<string>> Plan,
        Func<LeadWorkerCall, Action<Guid>, CancellationToken, Task<LeadWorkerReport>> Execute,
        Func<LeadSnapshot, Task> Publish, Func<CancellationToken, Task<IDisposable>> Acquire) services, CancellationToken token)
    {
        Snapshot = snapshot;
        _plan = services.Plan;
        _execute = services.Execute;
        _publish = services.Publish;
        _acquire = services.Acquire;
        _token = token;
    }

    internal void Configure(LeadSettings settings)
    {
        _persistenceFailed = false;
        Snapshot = Snapshot with { Settings = settings, Enabled = true };
        Publish();
        Pump();
    }

    internal void Stop()
    {
        if (!Snapshot.Enabled)
        {
            return;
        }
        Snapshot = Snapshot with { Enabled = false };
        Publish();
    }

    internal void Submit(string prompt)
    {
        if (!Snapshot.Enabled || _token.IsCancellationRequested)
        {
            return;
        }
        var request = new LeadRequestEntry(Guid.NewGuid(), prompt);
        Snapshot = Snapshot with { Requests = [.. Snapshot.Requests, request] };
        Publish();
        Track(PlanAsync(request, Snapshot.Tasks));
    }

    internal void Retry(Guid id, string feedback)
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
        if (request is not null)
        {
            ChangeRequest(request with { Planning = true, Error = null });
            Track(PlanAsync(request, Snapshot.Tasks));
        }
    }

    internal async Task WaitAsync()
    {
        while (_operations.Count > 0)
        {
            var current = _operations.ToArray();
            await Task.WhenAll(current);
            _operations.RemoveWhere(operation => operation.IsCompleted);
        }
    }

    private async Task PlanAsync(LeadRequestEntry request, IReadOnlyList<LeadTaskEntry> existing)
    {
        try
        {
            await _publishTail;
            if (_persistenceFailed || !Snapshot.Enabled)
            {
                ChangeRequest(request with { Planning = false, Error = "Lead was stopped before planning began." });
                return;
            }
            var prompt = LeadPrompts.Plan(request.Prompt, existing);
            var response = await _plan(prompt, _token);
            var plan = LeadPlan.Parse(response, (request.Id, existing));
            if (_token.IsCancellationRequested)
            {
                return;
            }
            Snapshot = Snapshot with { Tasks = [.. Snapshot.Tasks, .. plan] };
            ChangeRequest(request with { Planning = false });
            Pump();
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            ChangeRequest(request with { Planning = false, Error = ErrorText(error) });
        }
    }

    private void Pump()
    {
        if (!Snapshot.Enabled || _token.IsCancellationRequested)
        {
            return;
        }

        var rows = Snapshot.Tasks.ToArray();
        for (var i = 0; i < rows.Length && _running.Count < ParallelLimit; i++)
        {
            var row = Current(rows[i].Id);
            if (row.Status is not (LeadTaskStatus.Queued or LeadTaskStatus.Review) || _running.Contains(row.Id) ||
                !row.Dependencies.All(id => Snapshot.Tasks.Any(dependency => dependency.Id == id &&
                    dependency.Status == LeadTaskStatus.Accepted)) ||
                Snapshot.Tasks.Any(other => _running.Contains(other.Id) && LeadPlan.Conflicts(row, other)))
            {
                continue;
            }
            var profile = row.Worker ?? Snapshot.Settings.Worker;
            var reviewOnly = row.Status == LeadTaskStatus.Review;
            row = row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Running, Worker = profile };
            _running.Add(row.Id);
            ChangeTask(row);
            Track(ExecuteAsync(row, profile, reviewOnly));
        }
    }

    private async Task ExecuteAsync(LeadTaskEntry row, Parley.Desktop.Workspace.BackendProfile profile, bool reviewOnly)
    {
        try
        {
            await _publishTail;
            if (!Snapshot.Enabled || _persistenceFailed)
            {
                ChangeTask(row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Queued });
                return;
            }

            using var lease = await _acquire(_token);
            if (!Snapshot.Enabled || _persistenceFailed)
            {
                ChangeTask(row with { Status = reviewOnly ? LeadTaskStatus.Review : LeadTaskStatus.Queued });
                return;
            }

            if (!reviewOnly)
            {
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
            else if (decision.Decision == "revise" && row.Revisions < MaxRevisions && Snapshot.Enabled)
            {
                QueueRevision(row, decision.Feedback);
            }
            else
            {
                ChangeTask(row with { Status = LeadTaskStatus.Blocked, Feedback = decision.Feedback });
            }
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
