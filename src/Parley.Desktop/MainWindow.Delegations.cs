using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Automation;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Properties;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<Guid, DelegationRun> _delegationRuns = [];

    private string? _shownDelegationBar;

    private async Task<DelegationReply?> RunDelegationsAsync(ProjectChat parent, IReadOnlyList<ChatDelegation> requests,
        CancellationToken token)
    {
        var id = parent.Session.Id;
        var run = new DelegationRun(id, requests);
        _delegationRuns.Add(id, run);
        try
        {
            await PublishDelegationsAsync(parent, run);
            var executions = new Task[run.Steps.Count];
            for (var index = 0; index < executions.Length; index++)
            {
                executions[index] = RunDelegatedStepAsync(parent, (run, run.Steps[index]), token);
            }

            await Task.WhenAll(executions);
            token.ThrowIfCancellationRequested();
            var results = run.FormatResults();
            return new DelegationReply(results, status => FinishDelegationsAsync(parent, run, status));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FinishDelegationsAsync(parent, run, TurnStatus.Cancelled);
            throw;
        }
        catch
        {
            await FinishDelegationsAsync(parent, run, TurnStatus.Failed);
            throw;
        }
    }

    private async Task RunDelegatedStepAsync(ProjectChat parent, (DelegationRun Run, DelegationStep Step) task, CancellationToken token)
    {
        DelegationResult result;
        try
        {
            var child = await CreateDelegatedChatAsync(parent, task.Step.Request, token);
            task.Step.Start(child.Session.Id);
            var execution = child.ExecuteDelegatedAsync(task.Step.Request.Prompt, token);
            await PublishDelegationsAsync(parent, task.Run);
            result = await execution;
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Parley could not run a delegated chat: {error.GetType().Name}");
            result = new DelegationResult(TurnStatus.Failed, UiText.Get("DelegationFailed"));
        }

        var review = parent.Session.RolePreset?.HandoffMode != RoleHandoffMode.Auto;
        task.Step.Report(result, review);
        await PublishDelegationsAsync(parent, task.Run);
        if (review)
        {
            await task.Step.WaitForReviewAsync(token);
            await PublishDelegationsAsync(parent, task.Run);
        }
    }

    private async Task<ProjectChat> CreateDelegatedChatAsync(ProjectChat parent, ChatDelegation task, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_workspace.Find(parent.Root) is not { } project ||
            parent.Role?.AllowedTargets.Contains(task.Role, StringComparer.Ordinal) != true ||
            !_roleCatalog.Roles.TryGetValue(task.Role, out var role))
        {
            throw new InvalidOperationException("The handoff target is unavailable.");
        }

        var profiles = _workspace.ProfilesFor(project);
        var profile = role.ResolveProfile(parent.Session.Profile, profiles).Profile
            ?? throw new InvalidOperationException("The handoff target cannot resolve a provider and model.");
        var persistence = new ChatPersistence(parent.Root, _locks, _worktrees);
        var isolation = (parent.Configuration.Skills, UseWorktree: false, ScopedLease: true);
        var saved = await persistence.CreateAsync(profile, token, isolation);
        var mode = parent.Session.Mode == PermissionMode.DontAsk ? PermissionMode.DontAsk : PermissionMode.Manual;
        var session = saved with
        {
            ParentChat = parent.Session.Id,
            Title = SavedSession.TitleFromPrompt(task.Prompt),
            Role = role.Name,
            RolePreset = role,
            Mode = mode,
            PendingContext = parent.Transcript.Context(),
            DelegationDepth = parent.Session.DelegationDepth + 1
        };
        await UpdateProjectAsync(parent.Root, current => current with { Sessions = [.. current.Sessions, session] }, CancellationToken.None);
        var selection = (parent.Root, session, parent.Configuration);
        await OpenSelectedChatAsync(selection, token);
        if (!_closing)
        {
            RenderWorkspace();
        }

        return _chats.Find(session.Id) ?? throw new InvalidOperationException("The child chat could not be opened.");
    }

    private async Task FinishDelegationsAsync(ProjectChat parent, DelegationRun run, TurnStatus status)
    {
        run.Finish(status);
        await PublishDelegationsAsync(parent, run);
        _delegationRuns.Remove(parent.Session.Id);
        if (!_closing)
        {
            RenderChat();
        }
    }

    private async Task PublishDelegationsAsync(ProjectChat parent, DelegationRun run)
    {
        parent.SetDelegationReview(run.Steps.Any(step => step.Status == DelegationStatus.AwaitingReview));
        try
        {
            var id = parent.Session.Id;
            await UpdateProjectAsync(parent.Root, current =>
            {
                var history = new Dictionary<Guid, DelegationSnapshot>(current.DelegationHistory) { [id] = run.Snapshot() };
                return current with { DelegationHistory = history };
            }, CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning($"Parley could not save the delegation status: {error.GetType().Name}");
        }

        if (!_closing)
        {
            RenderChat();
        }
    }

    private DelegationSnapshot? ReadDelegations(ProjectChat chat)
    {
        var id = chat.Session.Id;
        if (_delegationRuns.TryGetValue(id, out var current))
        {
            return current.Snapshot();
        }

        if (chat.Session.ParentChat is { } parent && _delegationRuns.TryGetValue(parent, out var source))
        {
            var snapshot = source.Snapshot();
            if (snapshot.Rows.Any(row => row.ChildId == id))
            {
                return snapshot;
            }
        }

        var history = _workspace.Find(chat.Root)?.DelegationHistory;
        var previous = history?.GetValueOrDefault(id);
        if (previous is null && chat.Session.ParentChat is { } previousParent &&
            history?.GetValueOrDefault(previousParent) is { } parentRun && parentRun.Rows.Any(row => row.ChildId == id))
        {
            previous = parentRun;
        }

        return previous?.AsInterrupted();
    }

    private string DelegationDetailsState(ProjectChat chat)
    {
        var snapshot = ReadDelegations(chat);
        var delegations = snapshot is null ? string.Empty : string.Join(',', snapshot.Rows.Select(row => $"{row.Id}:{row.Status}:{row.ChildId}"));
        var sessions = Project?.Sessions.Select(session => $"{session.Id}:{_chats.Find(session.Id)?.Status}") ?? [];
        return delegations + "|" + string.Join(',', sessions);
    }

    private void RenderDelegationBar(ProjectChat? chat)
    {
        var state = chat is null ? null : DelegationBarState(chat);
        if (state is not null && state == _shownDelegationBar)
        {
            return;
        }

        _shownDelegationBar = state;
        DelegationBarButton.IsVisible = false;
        ChatBannerHost.Children.Clear();
        if (chat is null)
        {
            return;
        }

        if (Project is { } project && TrustCard(project) is { } trust)
        {
            ChatBannerHost.Children.Add(trust);
        }

        if (LineageBar(chat) is { } lineage)
        {
            ChatBannerHost.Children.Add(lineage);
        }

        var snapshot = ReadDelegations(chat);
        if (snapshot is not null && snapshot.ParentId == chat.Session.Id)
        {
            var running = snapshot.Rows.Count(row => row.Status is DelegationStatus.Running or DelegationStatus.Queued);
            var review = snapshot.Rows.Count(row => row.Status == DelegationStatus.AwaitingReview);
            var label = ActiveChatPane.DelegationBarLabel;
            label.Text = running > 0 && review > 0 ? UiText.Format("DelegationSummary", running, review)
                : review > 0 ? UiText.Format("DelegationNeedsReview", review) : UiText.Format("DelegationActive", running);
            label.Classes.Set("question", review > 0);
            DelegationBarButton.IsVisible = running + review > 0;
        }
        if (snapshot is not null && snapshot.Rows.Count > 0 &&
            (_delegationRuns.ContainsKey(snapshot.ParentId) || snapshot.Rows.Any(row => row.Status == DelegationStatus.Interrupted)))
        {
            var chain = ChainBar(chat, snapshot);
            ChatBannerHost.Children.Add(chain);
        }
    }

    private string DelegationBarState(ProjectChat chat)
    {
        var project = Project;
        var shared = project is null ? null : SharedSettings(project.Root);
        var trust = project is null ? string.Empty
            : $"{shared?.Fingerprint}:{project.TrustedSettingsFingerprint}:{project.DismissedSettingsFingerprint}";
        var parentId = chat.Session.ParentChat;
        var parent = parentId is { } id ? project?.Sessions.FirstOrDefault(session => session.Id == id) : null;
        var parentLabel = parent is null ? string.Empty : CommandPaletteIndex.SessionLabel(parent);
        var parentRunning = parentId is { } runningId && _chats.Find(runningId)?.IsRunning == true;
        var hasContext = parentId is not null && chat.Transcript.Context() is not null;
        var snapshot = ReadDelegations(chat);
        var rows = snapshot is null ? string.Empty : string.Join(',', snapshot.Rows.Select(row => $"{row.Title}:{row.Role}"));
        var runs = string.Join(',', _delegationRuns.Select(run => $"{run.Key}:{run.Value.Steps.Count}"));
        var delegations = DelegationDetailsState(chat);
        return string.Join('|', chat.Session.Id, _busyVisible, chat.IsRunning, trust, parentId, parentLabel, parentRunning,
            hasContext, rows, runs, delegations);
    }

    private Control? LineageBar(ProjectChat chat)
    {
        if (chat.Session.ParentChat is not { } parentId || Project is not { } project)
        {
            return null;
        }

        var parent = project.Sessions.FirstOrDefault(session => session.Id == parentId);
        var label = parent is null ? UiText.Get("ParentChatClosed") : UiText.Format("FromParentChat", CommandPaletteIndex.SessionLabel(parent));
        var back = new Button { Content = BannerContent(Appearance.IconGeometry.Back, label), IsEnabled = parent is not null && !_busyVisible };
        back.Classes.Add("quiet");
        back.Classes.Add("small");
        back.Click += (_, _) => RunAsync(() => SelectSessionAsync(chat.Root, parentId));
        var send = new Button { Content = BannerContent(Appearance.IconGeometry.CornerDownLeft, UiText.Get("SendResultBack")) };
        send.Classes.Add("small");
        var parentChat = _chats.Find(parentId);
        send.IsEnabled = !_busyVisible && parent is not null && !chat.IsRunning && parentChat?.IsRunning != true &&
            chat.Transcript.Context() is not null && !_delegationRuns.ContainsKey(parentId) &&
            _workspace.Find(chat.Root)?.LeadRuns.ContainsKey(parentId) != true;
        ToolTip.SetTip(send, UiText.Get(chat.IsRunning || parentChat?.IsRunning == true ? "SendResultBusy" : "SendResultBackHint"));
        send.Click += (_, _) => RunAsync(() => ShowContextHandoffAsync(chat, parent: parentId));
        Grid.SetColumn(send, 1);
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { back, send } };
        back.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        var bar = new Border { Child = layout, Padding = new Avalonia.Thickness(2) };
        bar.Classes.Add("strip-bar");
        return bar;
    }

    private Control ChainBar(ProjectChat chat, DelegationSnapshot snapshot)
    {
        var running = _delegationRuns.GetValueOrDefault(snapshot.ParentId);
        var delivered = snapshot.Rows.Count(row => row.Status == DelegationStatus.Delivered);
        var interrupted = running is null;
        var status = interrupted ? UiText.Get("ChainInterrupted")
            : string.Format(System.Globalization.CultureInfo.CurrentCulture, UiText.Get("ChainProgress"), delivered, snapshot.Rows.Count);
        var icon = new Appearance.LineIcon { Data = Appearance.IconGeometry.Network, Width = 14, Height = 14 };
        icon.Classes.Add("plan");
        var title = Appearance.Typography.Text(status, "small strong");
        var nodes = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var root = Project?.Sessions.FirstOrDefault(session => session.Id == snapshot.ParentId);
        var rootLabel = root is null ? UiText.Get("ChainRoot") : CommandPaletteIndex.SessionLabel(root);
        nodes.Children.Add(ChainNode((rootLabel, null), snapshot.ParentId, snapshot.ParentId == chat.Session.Id));
        for (var index = 0; index < snapshot.Rows.Count; index++)
        {
            var row = snapshot.Rows[index];
            var arrow = Appearance.Typography.Text("➜", "muted small");
            nodes.Children.Add(arrow);
            var key = row.Status == DelegationStatus.Failed ? "DelegationStepFailed" : "Delegation" + row.Status;
            var node = ChainNode(($"{row.Title} ({row.Role})", UiText.Get(key)), row.ChildId, row.ChildId == chat.Session.Id);
            nodes.Children.Add(node);
            if (row.Status == DelegationStatus.AwaitingReview && running?.Steps.FirstOrDefault(step => step.Id == row.Id) is { } pending)
            {
                var review = new Button { Content = UiText.Get("ReviewDelegationResult") };
                review.Classes.Add("small");
                review.Classes.Add("primary");
                review.Click += (_, _) => RunAsync(() => ShowDelegationResultAsync(pending));
                nodes.Children.Add(review);
            }
        }

        var header = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { icon, title } };
        var content = new StackPanel { Spacing = 6, Children = { header, nodes } };
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { content } };
        if (!interrupted)
        {
            var stop = new Button { Content = UiText.Get("StopChain"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
            stop.Classes.Add("small");
            stop.Classes.Add("danger");
            stop.Click += (_, _) => StopDelegations(snapshot.ParentId);
            Grid.SetColumn(stop, 1);
            layout.Children.Add(stop);
        }

        var bar = new Border { Child = layout, Padding = new Avalonia.Thickness(10, 8) };
        bar.Classes.Add("callout");
        bar.Classes.Add("plan");
        return bar;
    }

    private Button ChainNode((string Title, string? Status) label, Guid? target, bool current)
    {
        var text = label.Status is null ? label.Title : $"{label.Title} · {label.Status}";
        var node = new Button { Content = text, IsEnabled = target is not null && !_busyVisible };
        node.Classes.Add("pill");
        node.Classes.Add("chain-node");
        node.Classes.Set("selected", current);
        if (target is { } id && Project is { } project)
        {
            node.Click += (_, _) => RunAsync(() => SelectSessionAsync(project.Root, id));
        }

        return node;
    }

    private static StackPanel BannerContent(Avalonia.Media.Geometry icon, string text)
    {
        var glyph = new Appearance.LineIcon { Data = icon, Width = 14, Height = 14 };
        var label = new TextBlock { Text = text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        return new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { glyph, label } };
    }

    private void RenderDelegations(ProjectChat chat)
    {
        var snapshot = ReadDelegations(chat);
        if (snapshot is null)
        {
            return;
        }

        var current = _delegationRuns.GetValueOrDefault(snapshot.ParentId);
        for (var index = 0; index < snapshot.Rows.Count; index++)
        {
            var row = snapshot.Rows[index];
            var title = DetailLabel(row.Title);
            var key = row.Status == DelegationStatus.Failed ? "DelegationStepFailed" : "Delegation" + row.Status;
            var status = DetailLabel($"{row.Role} · {UiText.Get(key)}");
            status.Classes.Add("muted");
            var content = new StackPanel { Spacing = 4, Children = { title, status } };
            var actions = new WrapPanel { ItemSpacing = 5, LineSpacing = 4 };
            if (row.ChildId is { } child && child != chat.Session.Id)
            {
                var open = DetailButton("OpenDelegatedChat", () => RunAsync(() => SelectSessionAsync(chat.Root, child)));
                open.Classes.Add("quiet");
                actions.Children.Add(open);
            }

            if (row.Status == DelegationStatus.AwaitingReview && current?.Steps.FirstOrDefault(step => step.Id == row.Id) is { } pending)
            {
                var review = DetailButton("ReviewDelegationResult", () => RunAsync(() => ShowDelegationResultAsync(pending)));
                actions.Children.Add(review);
            }

            if (actions.Children.Count > 0)
            {
                content.Children.Add(actions);
            }

            var card = new Border { Child = content };
            card.Classes.Add("inset");
            ChatDetailsContent.Children.Add(card);
        }

        if (current is not null)
        {
            var stop = DetailButton("StopChain", () => StopDelegations(snapshot.ParentId));
            stop.Classes.Add("danger");
            ChatDetailsContent.Children.Add(stop);
        }
    }

    private async Task ShowDelegationResultAsync(DelegationStep step)
    {
        if (step.Status != DelegationStatus.AwaitingReview || step.Result is not { } result)
        {
            return;
        }

        var title = UiText.Get("ReviewDelegationResult");
        var text = string.IsNullOrWhiteSpace(result.Text) ? UiText.Get("DelegationNoOutput") : result.Text;
        var output = ChatMarkdown.Render(text);
        var preview = new ScrollViewer { Content = output, MaxHeight = 340, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var include = UiText.Get("ReturnDelegationResult");
        var withhold = UiText.Get("WithholdDelegationResult");
        var close = UiText.Get("CancelAction");
        var choice = await ChoiceDialog.ShowAsync(this, (title, (Control)preview), include, withhold, close);
        if (choice is 0 or 1 && step.Decide(include: choice == 0))
        {
            RenderChat();
        }
    }

    private void StopDelegations(Guid parentId)
    {
        var parent = _chats.Find(parentId);
        if (parent is null)
        {
            return;
        }

        while (parent.Session.ParentChat is { } source &&
            _delegationRuns.TryGetValue(source, out var run) && run.Steps.Any(step => step.ChildId == parent.Session.Id) &&
            _chats.Find(source) is { } ancestor)
        {
            parent = ancestor;
        }

        parent.ClearQueue();
        parent.Cancel(false);
    }
}
