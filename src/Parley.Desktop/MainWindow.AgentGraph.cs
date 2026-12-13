using Avalonia.Controls;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Panels;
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
        if (SettingsView.IsVisible)
        {
            CloseSettings();
        }
        if (_graphScreen is null)
        {
            var screen = new AgentGraphScreen();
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

    private void ShowWorkspaceScreen()
    {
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
            AgentRevision(active.Transcript) + DelegationDetailsState(active) +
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
        var nodes = AgentGraphBuilder.Build(active.Transcript.Lines, (SessionTitle(active), active.IsRunning)).ToList();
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
        return nodes;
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
