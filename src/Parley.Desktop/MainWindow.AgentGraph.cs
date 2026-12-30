using Avalonia.Controls;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Panels;
using Parley.Desktop.Chat.Lead;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private AgentGraphScreen? _graphScreen;
    private (Guid? Id, string Status)? _graphState;

    private void ShowAgentGraph()
    {
        LeavePersonalDot();
        if (SettingsView.IsVisible)
        {
            CloseSettings();
        }
        if (_graphScreen is null)
        {
            var screen = new AgentGraphScreen(_workspace.Preferences.AgentGraphDetailsWidth);
            screen.DetailsWidthChanged += SaveAgentGraphDetailsWidth;
            screen.Closed += ShowWorkspaceScreen;
            screen.OpenWindow += () =>
            {
                if (Chat is { } chat)
                {
                    OpenAgentWindow(chat);
                }
            };
            screen.OpenChat += id => RunAsync(async () =>
            {
                if (Project is { } project)
                {
                    await SelectSessionAsync(project.Root, id);
                    await _selectionLoad;
                    if (Project?.SelectedSession == id)
                    {
                        ShowWorkspaceScreen();
                    }
                }
            });
            screen.AddActions += AddGraphActions;
            _graphScreen = screen;
            AgentGraphHost.Content = screen;
        }

        AgentGraphHost.IsVisible = true;
        _graphState = null;
        RenderChat();
    }

    private void SaveAgentGraphDetailsWidth(double width)
    {
        if (_closing || width == _workspace.Preferences.AgentGraphDetailsWidth) return;
        _workspace = _workspace with { Preferences = _workspace.Preferences with { AgentGraphDetailsWidth = width } };
        _graphScreen?.SetPreferredDetailsWidth(width);
        _appearanceSave = SaveAgentGraphDetailsWidthAsync(_appearanceSave, width);
    }

    private async Task SaveAgentGraphDetailsWidthAsync(Task previous, double width)
    {
        try
        {
            await previous;
            await _store.UpdateAsync(state => state with { Preferences = state.Preferences with { AgentGraphDetailsWidth = width } }, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            ShowToast(new Shell.Toast(Shell.ToastLevel.Error, UiText.Get("WorkspaceFailure")));
        }
    }

    private void ShowWorkspaceScreen()
    {
        LeavePersonalDot();
        if (SettingsView.IsVisible)
        {
            CloseSettings();
        }
        AgentGraphHost.IsVisible = false;
        RenderChat();
    }

    private void RefreshAgentGraph(ProjectChat? chat)
    {
        if (!AgentGraphHost.IsVisible || _graphScreen is not { } graph)
        {
            return;
        }

        graph.SetPreferredDetailsWidth(_workspace.Preferences.AgentGraphDetailsWidth);
        var active = Chat;
        if (active is null)
        {
            _graphState = null;
            graph.Show(UiText.Get("NoChatOpen"), [], TranscriptContextFor(null));
            return;
        }
        if (chat is not null && !WorkspacePaths.Equal(chat.Root, active.Root))
        {
            return;
        }

        var related = _workspace.Find(active.Root)?.Sessions ?? [];
        var revision = $"{SessionTitle(active)}:{active.Session.Profile.Model}:{active.Session.WorktreeBranch}:" +
            AgentRevision(active.Transcript) + DelegationDetailsState(active) + LeadGraphRevision(active) +
            string.Join('|', related.Select(session => _chats.Find(session.Id)?.Transcript.Lines.Count));
        var signature = ((Guid?)active.Session.Id, revision);
        if (_graphState == signature)
        {
            return;
        }
        _graphState = signature;
        var nodes = GraphNodes(active);
        graph.Show(SessionTitle(active), nodes, TranscriptContextFor(active));
    }

    private IReadOnlyList<AgentNode> GraphNodes(ProjectChat active)
    {
        var snapshot = ReadDelegations(active);
        var related = _workspace.Find(active.Root)?.Sessions ?? [];
        var lead = LeadState(active);
        var leadRunning = lead is not null && (lead.Requests.Any(request => request.Planning) ||
            lead.Tasks.Any(row => row.Status is LeadTaskStatus.Running || (row.Status == LeadTaskStatus.Review &&
                _leadRuns.TryGetValue(active.Session.Id, out var current) && current.Run.IsExecuting(row.Id))));
        var nodes = AgentGraphBuilder.Build(active.Transcript.Lines, (SessionTitle(active), active.IsRunning || leadRunning)).ToList();
        if (nodes.Count > 0)
        {
            nodes[0] = nodes[0] with
            {
                SessionId = active.Session.Id, Provider = active.Session.Profile.Kind, Model = active.Session.Profile.Model,
                Branch = active.Session.WorktreeBranch ?? (active.HasWorktree ? GitWorktrees.Branch(active.Session.Id) : null)
            };
        }
        if (snapshot is not null)
        {
            for (var index = 0; index < snapshot.Rows.Count; index++)
            {
                var row = snapshot.Rows[index];
                if (row.ChildId == active.Session.Id)
                {
                    continue;
                }
                var session = related.FirstOrDefault(item => item.Id == row.ChildId);
                var child = row.ChildId is { } id ? _chats.Find(id) : null;
                var tools = child?.Transcript.Lines.Count(line => line.Tool is not null) ?? 0;
                var activity = child?.Transcript.Lines.Where(line => line.Tool is not null).TakeLast(8).ToArray() ?? [];
                var status = row.Status switch
                {
                    DelegationStatus.Running => ToolRunStatus.Running,
                    DelegationStatus.Failed => ToolRunStatus.Failed,
                    DelegationStatus.Cancelled or DelegationStatus.Interrupted or DelegationStatus.Withheld => ToolRunStatus.Stopped,
                    _ => ToolRunStatus.Done
                };
                nodes.Add(new AgentNode(row.Id.ToString("D"), AgentGraphBuilder.MainId, row.Title)
                {
                    SessionId = row.ChildId, Status = status, Delegation = row.Status, Type = row.Role,
                    Provider = session?.Profile.Kind ?? BackendKind.None, Model = session?.Profile.Model, Branch = session?.WorktreeBranch,
                    ToolCalls = tools, Activity = activity, LastTool = activity.LastOrDefault()?.Tool?.Name
                });
            }
        }
        if (lead is not null)
        {
            if (nodes.Count > 0 && !leadRunning && lead.Tasks.Any(row => row.Status != LeadTaskStatus.Accepted))
            {
                nodes[0] = nodes[0] with { Status = lead.Enabled ? ToolRunStatus.None : ToolRunStatus.Stopped,
                    StatusKeyOverride = lead.Enabled ? "LeadAwaitingDecision" : "LeadPaused" };
            }
            var known = nodes.Select(node => node.SessionId).OfType<Guid>().ToHashSet();
            for (var i = 0; i < lead.Tasks.Count; i++)
            {
                var row = lead.Tasks[i];
                if (row.AgentId is { } agent && known.Add(agent))
                {
                    nodes.Add(LeadGraphNode((agent, row.Title, row.Role), related, row));
                }
                if (row.ReviewerId is { } reviewer && known.Add(reviewer))
                {
                    nodes.Add(LeadGraphNode((reviewer, "Review: " + row.Title, "Reviewer"), related, row));
                }
                for (var j = 0; j < row.RetiredAgents.Count; j++)
                {
                    var retired = row.RetiredAgents[j];
                    if (known.Add(retired))
                    {
                        var node = LeadGraphNode((retired, "Retired: " + row.Title, row.Role), related, row);
                        nodes.Add(node with { Status = ToolRunStatus.Stopped });
                    }
                }
            }
            if (nodes.Count > 0)
            {
                nodes[0] = nodes[0] with { Type = nodes.Count(node => node.ParentId == AgentGraphBuilder.MainId).ToString(System.Globalization.CultureInfo.InvariantCulture) };
            }
        }
        return nodes;
    }

    private string LeadGraphRevision(ProjectChat chat)
    {
        var lead = LeadState(chat);
        return lead is null ? string.Empty : $"{lead.Enabled}:" + string.Join('|', lead.Tasks.Select(row =>
            $"{row.Id}:{row.Status}:{row.AgentId}:{row.ReviewerId}:{row.Revisions}:{row.RetiredAgents.Count}"));
    }

    private AgentNode LeadGraphNode((Guid Id, string Title, string Role) worker, IReadOnlyList<SavedSession> sessions, LeadTaskEntry row)
    {
        var session = sessions.FirstOrDefault(item => item.Id == worker.Id);
        var child = _chats.Find(worker.Id);
        var running = child?.IsRunning == true;
        var activity = child?.Transcript.Lines.Where(line => line.Tool is not null).TakeLast(8).ToArray() ?? [];
        var status = running ? ToolRunStatus.Running : row.Status == LeadTaskStatus.Blocked ? ToolRunStatus.None : ToolRunStatus.Done;
        return new AgentNode(worker.Id.ToString("D"), AgentGraphBuilder.MainId, worker.Title)
        {
            SessionId = worker.Id, Status = status, StatusKeyOverride = status == ToolRunStatus.None ? "LeadAwaitingDecision" : null, Type = worker.Role, Provider = session?.Profile.Kind ?? BackendKind.None,
            Model = session?.Profile.Model, Prompt = row.Brief, Result = worker.Role == "Reviewer" ? row.Feedback : row.Result,
            ToolCalls = child?.Transcript.Lines.Count(line => line.Tool is not null) ?? 0,
            Activity = activity, LastTool = activity.LastOrDefault()?.Tool?.Name
        };
    }

    private void AddGraphActions(AgentNode node, StackPanel panel)
    {
        if (node.SessionId is { } id && _chats.Find(id) is { IsRunning: true } running)
        {
            var stop = DetailButton("StopTask", () => running.Cancel(false));
            panel.Children.Add(stop);
        }
        if (node.SessionId is { } sourceId && _chats.Find(sourceId) is { IsRunning: false } source &&
            source.Session.ParentChat is { } parent && !_delegationRuns.ContainsKey(parent) &&
            _workspace.Find(source.Root)?.LeadRuns.ContainsKey(parent) != true &&
            _chats.Find(parent)?.IsRunning != true && source.Transcript.Context() is not null &&
            _workspace.Find(source.Root)?.Sessions.Any(session => session.Id == parent) == true)
        {
            var send = DetailButton("SendResultBack", () => RunAsync(() => ShowContextHandoffAsync(source, parent: parent)));
            panel.Children.Add(send);
        }

        if (node.Delegation == DelegationStatus.AwaitingReview && Guid.TryParse(node.Id, out var stepId) &&
            _delegationRuns.Values.SelectMany(run => run.Steps).FirstOrDefault(step => step.Id == stepId) is { } pending)
        {
            var review = DetailButton("ReviewDelegationResult", () => RunAsync(() => ShowDelegationResultAsync(pending)));
            panel.Children.Add(review);
        }
    }
}
