using Parley.Core;
using Parley.Desktop.Properties;
using System.Text.Json;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Chat;

internal sealed class ChatTranscript
{
    private readonly List<ChatLine> _lines = [];
    private Guid _textTurn;
    private ChatLine? _response;
    private Guid _backendTurn;
    private string? _backendCandidate;
    private readonly List<(Guid Turn, string Prompt, string Response)> _completed = [];
    private Guid _currentTurn;
    private Guid _todoTurn;
    private Guid? _explicitPlanTurn;
    private (Guid Turn, string Text)? _pendingModeResponse;
    private string? _prompt;
    private readonly System.Text.StringBuilder _reply = new();
    private readonly System.Text.StringBuilder _turnReasoning = new();
    private readonly Dictionary<(Guid Turn, string Id), ChatLine> _tools = [];
    private readonly HashSet<int> _updatedRows = [];
    private readonly Dictionary<ChatLine, int> _toolRows = [];
    private readonly Dictionary<Guid, int> _userRows = [];
    private ChatLine? _thinking;
    private readonly ChatUsage _usage = new();
    private readonly Dictionary<ChatLine, ChatLine> _nested = [];
    private readonly Dictionary<Guid, Dictionary<string, string>> _parents = [];
    private readonly HashSet<string> _backgroundTools = new(StringComparer.Ordinal);
    private Guid? _deferredStart;
    private string? _pendingPrompt;
    private IReadOnlyList<AttachmentPreview> _pendingFiles = [];
    private readonly List<ChatLine> _additionalInputs = [];
    private readonly Dictionary<Guid, int> _imageRows = [];
    private readonly Dictionary<Guid, Dictionary<string, IReadOnlyList<AttachmentPreview>>> _turnImages = [];
    private readonly Dictionary<(Guid Turn, string Id), AttachmentPreview> _capturedImages = [];

    internal IReadOnlyList<ChatLine> Lines => _lines;
    internal string LatestReply => _reply.ToString();
    internal string? BackendSessionId { get; private set; }
    internal long HistoryPosition { get; private set; }
    internal ChatUsage Usage => _usage;
    internal TurnProgress? Progress { get; private set; }
    internal string? LastErrorCode { get; private set; }
    internal int ErrorRevision { get; private set; }
    internal string? LatestPlan { get; private set; }
    internal bool LatestPlanIsModeResponse { get; private set; }
    internal bool HoldPlanResponse { get; set; }
    internal Guid? ReviewableResponse { get; private set; }
    private Guid? _retiredResponseReview;
    internal IReadOnlyList<ChatTodo> Todos { get; private set; } = [];
    internal int TodoRevision { get; private set; }
    internal bool HasIncompleteTurn { get; private set; }
    internal string ModelLabel { get; set; } = string.Empty;
    internal Func<string, string?>? ResolveParent { get; set; }

    internal string? TurnTitle(Guid turn)
    {
        if (!_userRows.TryGetValue(turn, out var row))
        {
            return null;
        }

        var content = _lines[row].Content;
        var length = Math.Min(content.Length, 100);
        if (length > 0 && char.IsHighSurrogate(content[length - 1]))
        {
            length--;
        }
        return content.ToString(0, length).ReplaceLineEndings(" ");
    }

    internal IReadOnlyList<int> ReadUpdatedRows()
    {
        var result = _updatedRows.ToArray();
        _updatedRows.Clear();
        return result;
    }

    internal void Restore(SessionHistoryEntry entry, ToolImagePresentation? prepared = null, IReadOnlyList<AttachmentPreview>? restored = null)
    {
        HistoryPosition = entry.Position;
        var record = entry.Record;
        if (_deferredStart is { } deferred)
        {
            _deferredStart = null;
            if (record is { Kind: "notice", Code: TurnStarted.ContinuationNotice } && record.TurnId == deferred)
            {
                BeginContinuation(deferred, trackModel: false);
                return;
            }

            BeginTurn(deferred, ChatContext.DisplayPrompt(string.Empty), trackModel: false);
        }

        if (record.Kind is "text" or "tool_started" or "approval_requested" ||
            record is { Kind: "turn_finished", Status: nameof(TurnStatus.Completed) })
        {
            AcceptPrompt();
        }

        switch (record.Kind)
        {
            case "turn_started" when record.Code == TurnInput.PendingNotice:
                BeginTurn(record.TurnId, null, trackModel: false);
                _pendingPrompt = ChatContext.DisplayPrompt(record.Prompt);
                break;
            case "turn_started" when record.Prompt is { Length: 0 } && record.ImageCount is null:
                _deferredStart = record.TurnId;
                _currentTurn = record.TurnId;
                HasIncompleteTurn = true;
                break;
            case "turn_started":
                BeginTurn(record.TurnId, ChatContext.DisplayPrompt(record.Prompt), trackModel: false);
                break;
            case "text":
                AddText(record.TurnId, record.Text);
                break;
            case "notice":
                if (record.Code == TurnInput.AcceptedNotice)
                {
                    AcceptPrompt();
                }
                else if (record.Code == TurnInput.Notice)
                {
                    AddInput(record.Text, []);
                }
                else if (record.Code == "desktop_reasoning")
                {
                    Add("SpeakerThinking", record.Text);
                }
                else if (record.Code == "desktop_plan")
                {
                    LatestPlan = record.Text;
                    if (record.Status is "explicit" or "mode_response")
                    {
                        _explicitPlanTurn = record.TurnId;
                        LatestPlanIsModeResponse = record.Status == "mode_response";
                        HidePlanText(record.TurnId, record.Text);
                    }
                    else if (record.Status is "checklist")
                    {
                        _explicitPlanTurn = null;
                        LatestPlanIsModeResponse = false;
                    }
                }
                else if (record.Code == "desktop_todos" && record.Text is { } todos)
                {
                    RestoreTodos(todos);
                }
                else if (record.Code == "desktop_usage" && record.Text is { } saved)
                {
                    RestoreUsage(record.TurnId, saved);
                }
                else if (record.Code == "desktop_tool_parents" && record.Text is { } parents)
                {
                    RestoreParents(record.TurnId, parents);
                }
                else if (record.Code == "desktop_attachments" && record.Text is { } attachments)
                {
                    if (restored is not null)
                    {
                        RestoreAttachmentList(record, restored);
                    }
                    else
                    {
                        RestoreAttachments(record, attachments);
                    }
                }
                else if (record.Code is "desktop_captured_image" or "desktop_tool_images" && record.Text is { } image && record.CallId is { } imageCall)
                {
                    if (restored is not null)
                    {
                        if (_tools.TryGetValue((record.TurnId, imageCall), out var tool) && tool.Tool is { } call && restored.Count > 0)
                        {
                            call.GalleryImages = true;
                            RestoreToolImages(record.TurnId, imageCall, restored);
                        }
                    }
                    else if (record.Code == "desktop_captured_image")
                    {
                        RestoreCapturedImage(record.TurnId, (imageCall, image));
                    }
                }
                else if (record.Code == "desktop_tool_times" && record.Text is { } times)
                {
                    RestoreToolTimes(record.TurnId, times);
                }
                else
                {
                    Add("SpeakerNotice", record.Text, record.Code);
                }
                break;
            case "tool_started":
                StartTool(record.TurnId, (record.CallId, record.Tool, record.ArgumentsJson, null));
                break;
            case "tool_input" when record.UpdatedArgumentsJson is { } snapshot:
                ReplaceToolInput(record.TurnId, record.CallId, snapshot);
                break;
            case "tool_input":
                UpdateTool(record.TurnId, (record.CallId, record.ArgumentsJson, false, null, null, null));
                break;
            case "tool_completed":
                UpdateTool(record.TurnId, (record.CallId, record.Result, true, null, prepared, record.Text), record.IsError == true);
                break;
            case "openai_round" when record.Code == "plan_mode_response" && record.Text is { } response:
                StageModeResponse(record.TurnId, response);
                break;
            case "approval_requested" when record.Tool == "ExitPlanMode":
                ReadApprovalPlan(record.TurnId, record.ArgumentsJson);
                break;
            case "approval_settled" when Enum.TryParse<ApprovalOutcome>(record.Status, true, out var outcome):
                RecordApproval(record.TurnId, record.CallId, outcome);
                break;
            case "usage":
                _usage.Add(record.TurnId, record.InputTokens ?? 0, record.OutputTokens ?? 0);
                break;
            case "error":
                RecordError(record.Code);
                break;
            case "backend_session_started":
                NoteBackendSession(record.TurnId, record.BackendSessionId);
                break;
            case "turn_finished":
                Finish(record.TurnId, record.Status == nameof(TurnStatus.Completed));
                break;
        }
    }

    internal void Advance(SessionHistoryEntry entry) => HistoryPosition = entry.Position;

    internal bool DiscardResponseReview(Guid turn)
    {
        if (ReviewableResponse != turn)
            return false;
        _retiredResponseReview = turn;
        ReviewableResponse = null;
        return true;
    }

    internal void BeginRuntime()
    {
        HoldPlanResponse = false;
        ReviewableResponse = null;
        BackendSessionId = null;
        HistoryPosition = 0;
        _backendTurn = Guid.Empty;
        _backendCandidate = null;
        _response = null;
        _thinking = null;
        _usage.ResetProvider();
        ForgetClaudeTaskIdentity();
    }

    internal IReadOnlyList<SessionRecord> Presentation(Guid turn, bool includeImages = true)
    {
        var result = new List<SessionRecord>();
        if (_turnReasoning.Length > 0)
        {
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_reasoning", Text = _turnReasoning.ToString() });
        }

        if (LatestPlan is { Length: > 0 } plan)
        {
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_plan", Text = plan,
                Status = LatestPlanIsModeResponse ? "mode_response" : _explicitPlanTurn is null ? "checklist" : "explicit" });
        }

        if (_todoTurn == turn)
        {
            var todos = JsonSerializer.Serialize(Todos);
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_todos", Text = todos });
        }

        if (_usage.ReadTurn(turn) is { } usage)
        {
            var detail = JsonSerializer.Serialize(usage);
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_usage", Text = detail });
        }

        if (_parents.TryGetValue(turn, out var links) && links.Count > 0)
        {
            var parents = JsonSerializer.Serialize(links);
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_tool_parents", Text = parents });
        }

        if (includeImages && _userRows.TryGetValue(turn, out var row) && _lines[row].Attachments is { Count: > 0 } files)
        {
            var attachments = JsonSerializer.Serialize(files);
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_attachments", Text = attachments });
        }

        for (var index = 0; index < _additionalInputs.Count; index++)
        {
            var line = _additionalInputs[index];
            if (includeImages && line.TurnId == turn && line.Attachments.Count > 0)
            {
                var attachments = JsonSerializer.Serialize(line.Attachments);
                var key = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                result.Add(new SessionRecord("notice", turn) { Code = "desktop_attachments", Text = attachments, CallId = key });
            }
        }

        foreach (var capture in _capturedImages)
        {
            if (includeImages && capture.Key.Turn == turn)
            {
                var snapshot = JsonSerializer.Serialize(capture.Value);
                var record = new SessionRecord("notice", turn) { Code = "desktop_captured_image", CallId = capture.Key.Id, Text = snapshot };
                result.Add(record);
            }
        }

        var times = _tools.Where(item => item.Key.Turn == turn && item.Value.StartedAt is not null && item.Value.FinishedAt is not null)
            .ToDictionary(item => item.Key.Id, item => new[] { item.Value.StartedAt!.Value, item.Value.FinishedAt!.Value });
        if (times.Count > 0)
        {
            result.Add(new SessionRecord("notice", turn) { Code = "desktop_tool_times", Text = JsonSerializer.Serialize(times) });
        }

        return result;
    }

    private void RestoreToolTimes(Guid turn, string json)
    {
        try
        {
            var times = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset[]?>>(json);
            if (times is null)
            {
                return;
            }
            foreach (var (id, time) in times)
            {
                if (time is { Length: 2 } && time[1] >= time[0] && _tools.TryGetValue((turn, id), out var line))
                {
                    line.StartedAt = time[0];
                    line.FinishedAt = time[1];
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    internal string? Context()
    {
        const int limit = 12_000;
        var remaining = limit;
        var messages = new List<string>();
        for (var index = _completed.Count - 1; index >= 0 && messages.Count < 10 && remaining > 0; index--)
        {
            var completed = _completed[index];
            var pair = $"User: {completed.Prompt}\nAssistant: {completed.Response}";
            if (pair.Length > remaining && messages.Count > 0)
            {
                break;
            }

            var count = Math.Min(pair.Length, remaining);
            if (count < pair.Length && char.IsHighSurrogate(pair[count - 1]))
            {
                count--;
            }

            messages.Add(pair[..count]);
            remaining -= count + 2;
        }

        messages.Reverse();
        return messages.Count == 0 ? null : string.Join("\n\n", messages);
    }

    internal string[] HandoffMessages(ChatLine? through, bool responseOnly)
    {
        var complete = _completed.Select(turn => turn.Turn).ToHashSet();
        var cutoff = through is null ? _lines.Count - 1 : _lines.IndexOf(through);
        var messages = new List<string>();
        for (var index = cutoff; index >= 0 && messages.Count < 50; index--)
        {
            var line = _lines[index];
            if (!complete.Contains(line.TurnId) || line.Label is not ("SpeakerUser" or "SpeakerParley") ||
                responseOnly && line.Label == "SpeakerUser")
            {
                continue;
            }

            var label = line.Label == "SpeakerUser" ? "User" : "Assistant";
            var length = Math.Min(line.Content.Length, 12_000);
            if (length < line.Content.Length && char.IsHighSurrogate(line.Content[length - 1]))
            {
                length--;
            }

            messages.Add($"{label}: {line.Content.ToString(0, length)}");
        }

        messages.Reverse();
        return messages.ToArray();
    }

    internal void BeginTurn(Guid turn, string? prompt, bool trackModel = true)
    {
        _additionalInputs.Clear();
        _pendingPrompt = null;
        _pendingFiles = [];
        _currentTurn = turn;
        _prompt = prompt;
        _reply.Clear();
        _turnReasoning.Clear();
        HoldPlanResponse = false;
        ReviewableResponse = null;
        _pendingModeResponse = null;
        Progress = null;
        LastErrorCode = null;
        HasIncompleteTurn = true;
        if (trackModel)
        {
            _usage.SetModel(turn, ModelLabel);
        }
        if (prompt is not null)
        {
            _pendingPrompt = prompt;
            AcceptPrompt();
        }
    }

    internal void BeginPending(Guid turn, string? prompt, IReadOnlyList<AttachmentPreview> files)
    {
        BeginTurn(turn, null);
        _pendingPrompt = prompt;
        _pendingFiles = files;
    }

    internal void AcceptPrompt()
    {
        if (_pendingPrompt is not { } prompt)
        {
            return;
        }
        _prompt = prompt;
        _userRows[_currentTurn] = _lines.Count;
        var line = new ChatLine("SpeakerUser") { TurnId = _currentTurn, Attachments = _pendingFiles };
        line.Content.Append(prompt);
        _lines.Add(line);
        _pendingPrompt = null;
        _pendingFiles = [];
        _response = _thinking = null;
    }

    internal void AddInput(string? text, IReadOnlyList<AttachmentPreview> files)
    {
        AcceptPrompt();
        EndThinking();
        var prompt = ChatContext.DisplayPrompt(text);
        var line = new ChatLine("SpeakerUser") { TurnId = _currentTurn, Code = TurnInput.Notice, Attachments = files };
        line.Content.Append(prompt);
        _lines.Add(line);
        _additionalInputs.Add(line);
        _response = null;
    }

    internal void BeginContinuation(Guid turn, bool trackModel = true)
    {
        BeginTurn(turn, null, trackModel);
        var label = UiText.Get("BackgroundContinuation");
        _prompt = label;
        Add("SpeakerNotice", label, TurnStarted.ContinuationNotice);
    }

    internal void TrackBackgroundTask(BackgroundTask task, bool finished)
    {
        if (task.ToolUseId is not { } id)
        {
            return;
        }

        if (finished)
        {
            _backgroundTools.Remove(id);
        }
        else
        {
            _backgroundTools.Add(id);
        }

        ChatLine? line = null;
        foreach (var pair in _tools)
        {
            if (pair.Key.Id == id)
            {
                line = pair.Value;
                break;
            }
        }

        if (line?.Tool is not { } call)
        {
            return;
        }

        if (finished)
        {
            call.Status = task.Status switch
            {
                "failed" => ToolRunStatus.Failed,
                "stopped" or "killed" or "cancelled" => ToolRunStatus.Stopped,
                _ => ToolRunStatus.Done
            };
            if (!string.IsNullOrWhiteSpace(task.Summary))
            {
                call.Result = task.Summary;
            }

            line.FinishedAt = DateTimeOffset.UtcNow;
            line.Failed = call.Status == ToolRunStatus.Failed;
        }
        else
        {
            call.Status = ToolRunStatus.Running;
            line.FinishedAt = null;
            line.StartedAt ??= task.StartedAt ?? DateTimeOffset.UtcNow;
        }

        call.Revision++;
        if (_toolRows.TryGetValue(line, out var row))
        {
            _updatedRows.Add(row);
        }
    }

    internal void SetAttachments(Guid turn, IReadOnlyList<AttachmentPreview> attachments)
    {
        if (attachments.Count == 0)
        {
            return;
        }

        if (!_userRows.TryGetValue(turn, out var row))
        {
            row = _lines.Count;
            _userRows[turn] = row;
            _lines.Add(new ChatLine("SpeakerUser") { TurnId = turn });
        }

        _lines[row].Attachments = attachments;
        _updatedRows.Add(row);
    }

    internal void Publish(SessionEvent message, ToolImagePresentation? prepared = null)
    {
        switch (message)
        {
            case BackendEventReceived { Event: TextDelta text }:
                AddText(message.TurnId, text.Text);
                break;
            case BackendEventReceived { Event: ReasoningDelta reasoning }:
                AddReasoning(reasoning.Text);
                break;
            case BackendEventReceived { Event: ToolStarted tool }:
                StartTool(message.TurnId, (tool.Call.Id, tool.Call.Name, tool.Call.ArgumentsJson, DateTimeOffset.UtcNow));
                break;
            case BackendEventReceived { Event: ToolInputDelta tool }:
                UpdateTool(message.TurnId, (tool.CallId, tool.PartialJson, false, null, null, null));
                break;
            case BackendEventReceived { Event: ToolInputSnapshot tool }:
                ReplaceToolInput(message.TurnId, tool.CallId, tool.ArgumentsJson);
                break;
            case BackendEventReceived { Event: ToolCompleted tool }:
                UpdateTool(message.TurnId, (tool.CallId, tool.Result, true, DateTimeOffset.UtcNow, prepared, tool.StructuredResultJson), tool.IsError);
                break;
            case BackendEventReceived { Event: UsageReported usage }:
                _usage.Add(message.TurnId, usage);
                break;
            case BackendEventReceived { Event: ContextUsageReported context }:
                _usage.SetContext(context);
                break;
            case BackendEventReceived { Event: PlanLimitsReported limits }:
                _usage.Limits = limits;
                break;
            case BackendEventReceived { Event: PlanModeResponseReported response }:
                StageModeResponse(message.TurnId, response.Text);
                break;
            case BackendEventReceived { Event: Parley.Core.Codex.CodexPlanUpdated plan } when message.TurnId == _currentTurn:
                var steps = plan.Steps.Where(step => !string.IsNullOrWhiteSpace(step.Text))
                    .Select(step => new ChatTodo(step.Text, ChatTodo.ReadStatus(step.Status))).ToArray();
                SetTodos(steps, plan.Explanation);
                break;
            case BackendEventReceived { Event: BackendNotice { Code: TurnStarted.ContinuationNotice } }:
                break;
            case BackendEventReceived { Event: BackendNotice { Code: TurnInput.AcceptedNotice } }:
                AcceptPrompt();
                break;
            case BackendEventReceived { Event: BackendNotice { Code: TurnInput.Notice } sent }:
                AddInput(sent.Message, []);
                break;
            case BackendEventReceived { Event: BackendNotice notice }:
                Add("SpeakerNotice", notice.Message, notice.Code);
                break;
            case BackendEventReceived { Event: BackendSessionStarted { IsPending: false } started }:
                NoteBackendSession(message.TurnId, started.BackendSessionId);
                break;
            case BackendEventReceived { Event: TurnProgress progress }:
                Progress = progress;
                break;
            case ApprovalRequested approval when approval.Call.IsPlanReview || approval.Call.Name == "ExitPlanMode":
                ReadApprovalPlan(approval.TurnId, approval.Call.ArgumentsJson);
                break;
            case ApprovalSettled approval:
                RecordApproval(approval.TurnId, approval.CallId, approval.Outcome);
                break;
            case TurnFinished finished:
                Finish(message.TurnId, finished.Status == TurnStatus.Completed);
                if (finished.Status == TurnStatus.Completed && LatestPlanIsModeResponse && _explicitPlanTurn == message.TurnId &&
                    _currentTurn == message.TurnId && _retiredResponseReview != message.TurnId)
                    ReviewableResponse = message.TurnId;
                if (finished.Status is TurnStatus.Failed or TurnStatus.RateLimited or TurnStatus.TimedOut)
                {
                    RecordError(finished.ErrorCode);
                }
                break;
        }
    }

    internal void Add(string label, string? text, string? code = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        EndThinking();
        var line = new ChatLine(label) { TurnId = _currentTurn, Code = code };
        line.Content.Append(text);
        _lines.Add(line);
        _response = null;
    }

    internal void RecordError(string? code)
    {
        LastErrorCode = code;
        ErrorRevision++;
        var message = ErrorMessage(code);
        Add("SpeakerError", message);
    }

    private void Nest((Guid Turn, ChatLine Parent) owner, (ChatLine Child, string ParentId) nested)
    {
        owner.Parent.Tool!.Children.Add(nested.Child);
        nested.Child.Tool!.ParentId = nested.ParentId;
        _nested[nested.Child] = owner.Parent;
        _toolRows[nested.Child] = _toolRows[owner.Parent];
        if (!_parents.TryGetValue(owner.Turn, out var links))
        {
            links = new Dictionary<string, string>(StringComparer.Ordinal);
            _parents[owner.Turn] = links;
        }

        links[nested.Child.Tool.Id] = nested.ParentId;
    }

    private void RestoreParents(Guid turn, string payload)
    {
        Dictionary<string, string>? links;
        try
        {
            links = JsonSerializer.Deserialize<Dictionary<string, string>>(payload);
        }
        catch (JsonException)
        {
            return;
        }

        if (links is null)
        {
            return;
        }

        var moved = false;
        foreach (var link in links)
        {
            if (_tools.TryGetValue((turn, link.Key), out var child) && _tools.TryGetValue((turn, link.Value), out var parent) &&
                parent.Tool is not null && child.Tool is not null && !_nested.ContainsKey(child) && _lines.Remove(child))
            {
                Nest((turn, parent), (child, link.Value));
                moved = true;
            }
        }

        if (moved)
        {
            Reindex();
        }
    }

    private void Reindex()
    {
        _userRows.Clear();
        _imageRows.Clear();
        for (var index = 0; index < _lines.Count; index++)
        {
            var line = _lines[index];
            if (line.Tool is not null)
            {
                _toolRows[line] = index;
            }

            if (line.Label == "SpeakerUser" && line.Code != TurnInput.Notice)
            {
                _userRows[line.TurnId] = index;
            }

            if (line.Label == "SpeakerImages")
            {
                _imageRows[line.TurnId] = index;
            }
        }

        foreach (var pair in _nested)
        {
            var root = pair.Value;
            while (_nested.TryGetValue(root, out var above))
            {
                root = above;
            }

            _toolRows[pair.Key] = _toolRows[root];
        }
    }

    private void RecordApproval(Guid turn, string? call, ApprovalOutcome outcome)
    {
        if (call is not null && _tools.TryGetValue((turn, call), out var line))
        {
            line.Decision = outcome;
            _updatedRows.Add(_toolRows[line]);
        }
    }

    private void RestoreUsage(Guid id, string payload)
    {
        try
        {
            if (JsonSerializer.Deserialize<ChatTokenTurn>(payload) is { } turn && turn.Id == id)
            {
                _usage.Restore(turn);
            }
        }
        catch (JsonException)
        {
        }
    }

    private void RestoreAttachments(SessionRecord record, string payload)
    {
        if (payload.Length > 48_000_000)
        {
            return;
        }

        try
        {
            if (JsonSerializer.Deserialize<AttachmentPreview[]>(payload) is { Length: > 0 and <= 8 } files)
            {
                if (files.Any(file => file.ImageData is { Length: > AttachmentPreview.MaximumImageBytes }))
                {
                    return;
                }

                RestoreAttachmentList(record, files);
            }
        }
        catch (JsonException)
        {
        }
    }

    private void RestoreAttachmentList(SessionRecord record, IReadOnlyList<AttachmentPreview> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        if (record.CallId is null)
        {
            if (_currentTurn == record.TurnId && _pendingPrompt is not null && !_userRows.ContainsKey(record.TurnId))
            {
                _pendingFiles = files;
            }
            else
            {
                SetAttachments(record.TurnId, files);
            }
        }
        else if (int.TryParse(record.CallId, out var index) && index >= 0 && index < _additionalInputs.Count &&
            _additionalInputs[index].TurnId == record.TurnId)
        {
            var line = _additionalInputs[index];
            line.Attachments = files;
            var row = _lines.IndexOf(line);
            if (row >= 0)
            {
                _updatedRows.Add(row);
            }
        }
    }

    internal int AdditionalInputCount => _additionalInputs.Count;

    internal (string Name, string Arguments)? ToolDetails(Guid turn, string callId)
    {
        return _tools.TryGetValue((turn, callId), out var line) && line.Tool is { } tool
            ? (tool.Name, tool.Arguments.ToString()) : null;
    }

    private void RestoreTodos(string payload)
    {
        try
        {
            if (JsonSerializer.Deserialize<ChatTodo[]>(payload) is { } todos && todos.All(todo => todo is not null))
            {
                Todos = todos;
                if (todos.Length == 0 && _explicitPlanTurn is null)
                    LatestPlan = null;
                TodoRevision++;
            }
        }
        catch (JsonException)
        {
        }
    }

    internal static string ErrorMessage(string? code) => code switch
    {
        "claude_cli_not_found" => UiText.Get("ClaudeCliMissing"),
        "codex_cli_not_found" => UiText.Get("CodexCliMissing"),
        "claude_auth_required" => UiText.Get("ClaudeNeedsLogin"),
        "codex_auth_required" => UiText.Get("CodexNeedsLogin"),
        "openai_secret_unavailable" or "openai_authentication" => UiText.Get("OpenAiCredentialsMissing"),
        "preview_backend_exited" => UiText.Get("PreviewBackendExited"),
        "worktree_unavailable" => UiText.Get("WorktreeUnavailable"),
        "worktree_busy" => UiText.Get("WorktreeBusy"),
        "desktop_chat_ownership_lost" => UiText.Get("LeaseLost"),
        "desktop_retired_runtime_cleanup_failed" => UiText.Get("RetiredRuntimeCleanupFailed"),
        "background_restart_confirmation_required" => UiText.Get("BackgroundRestartConfirmationRequired"),
        "handoff_target_unavailable" => UiText.Get("HandoffTargetUnavailable"),
        null or "" => UiText.Get("TurnFailed"),
        _ => UiText.Format("TurnErrorCode", code)
    };

    private void AddText(Guid turn, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        EndThinking();
        if (_response is null || _textTurn != turn)
        {
            _response = new ChatLine("SpeakerParley") { TurnId = turn, PanelOnly = HoldPlanResponse && turn == _currentTurn };
            _lines.Add(_response);
            _textTurn = turn;
        }

        _response.Content.Append(text);
        if (turn == _currentTurn && _reply.Length < 12_000)
        {
            _reply.Append(text.AsSpan(0, Math.Min(text.Length, 12_000 - _reply.Length)));
        }
    }

    private void EndThinking()
    {
        if (_thinking is { FinishedAt: null, StartedAt: not null } thinking)
        {
            thinking.FinishedAt = DateTimeOffset.Now;
            if (_lines.LastIndexOf(thinking) is var row and >= 0)
            {
                _updatedRows.Add(row);
            }
        }

        _thinking = null;
    }

    private void AddReasoning(string text)
    {
        if (_thinking is null)
        {
            _thinking = new ChatLine("SpeakerThinking") { TurnId = _currentTurn, StartedAt = DateTimeOffset.Now };
            _lines.Add(_thinking);
            _response = null;
        }

        _thinking.Content.Append(text);
        if (_turnReasoning.Length < 120_000)
        {
            _turnReasoning.Append(text.AsSpan(0, Math.Min(text.Length, 120_000 - _turnReasoning.Length)));
        }
    }

    private void StartTool(Guid turn, (string? Id, string? Name, string? Arguments, DateTimeOffset? StartedAt) tool)
    {
        if (tool.Id is null || tool.Name is null)
        {
            return;
        }

        var key = (turn, tool.Id);
        if (_tools.ContainsKey(key))
        {
            return;
        }

        EndThinking();
        var call = new ChatToolCall(tool.Id, tool.Name);
        call.Arguments.Append(tool.Arguments);
        var line = new ChatLine("SpeakerTool") { Heading = tool.Name, PanelOnly = tool.Name is "Plan" or "ExitPlanMode",
            TurnId = turn, Tool = call, StartedAt = tool.StartedAt };
        line.Content.Append(tool.Arguments);
        _tools.Add(key, line);
        var parentId = ResolveParent?.Invoke(tool.Id);
        if (parentId is not null && _tools.TryGetValue((turn, parentId), out var parent) && parent.Tool is { } parentCall)
        {
            Nest((turn, parent), (line, parentId));
            parentCall.Revision++;
        }
        else
        {
            _toolRows.Add(line, _lines.Count);
            _lines.Add(line);
        }

        var activity = new ChatToolUsage(tool.Name);
        _usage.SetTool(key, activity);
        _response = null;
        _thinking = null;
        if (turn == _currentTurn && IsPlanTool(tool.Name))
        {
            ReadPlan(tool.Arguments);
        }
    }

    private void ReplaceToolInput(Guid turn, string? id, string arguments)
    {
        if (id is null || !_tools.TryGetValue((turn, id), out var line) || line.Tool is not { Status: ToolRunStatus.Running } call)
            return;
        call.Arguments.Clear().Append(arguments);
        line.Content.Clear().Append(arguments);
        call.Revision++;
        _updatedRows.Add(_toolRows[line]);
        for (var owner = line; _nested.TryGetValue(owner, out var parent);)
        {
            if (parent.Tool is { } parentCall)
                parentCall.Revision++;
            owner = parent;
        }
        if (turn == _currentTurn && IsPlanTool(call.Name))
            ReadPlan(arguments);
    }

    private void UpdateTool(Guid turn, (string? Id, string? Text, bool Finished, DateTimeOffset? FinishedAt, ToolImagePresentation? Images, string? Structured) update, bool failed = false)
    {
        if (update.Id is not { } id || !_tools.TryGetValue((turn, id), out var line))
        {
            return;
        }

        var text = update.Images is { } prepared ? prepared.Text : update.Text;
        var firstCompletion = update.Finished && line.Tool?.Status == ToolRunStatus.Running;
        if (line.Tool is { } call)
        {
            call.Revision++;
            if (update.Finished && !failed && _backgroundTools.Contains(id))
            {
                call.Result = text ?? string.Empty;
                if (update.Images is { Images.Count: > 0 } background)
                {
                    call.GalleryImages = true;
                    SetToolImages(turn, id, background.Images);
                    _updatedRows.Add(_toolRows[line]);
                }
                return;
            }

            if (update.Finished)
            {
                if (turn == _currentTurn && firstCompletion && !failed &&
                    call.ParentId is null && update.Structured is { } structured &&
                    ClaudeTaskProjection.Apply(Todos, call.Name, (call.Arguments.ToString(), structured)) is { } tasks)
                    SetTodos(tasks, null);
                call.Result = text ?? string.Empty;
                call.Status = failed ? ToolRunStatus.Failed : ToolRunStatus.Done;
            }
            else if (call.Arguments.Length == 2 && call.Arguments.ToString() == "{}")
            {
                call.Arguments.Clear().Append(update.Text);
            }
            else
            {
                call.Arguments.Append(update.Text);
            }
        }

        if (update.Finished)
        {
            line.FinishedAt = update.FinishedAt;
            line.Failed = failed;
            if (turn == _currentTurn && firstCompletion && !failed && IsPlanTool(line.Heading))
            {
                var arguments = line.Tool?.Arguments.ToString();
                ReadPlan(arguments);
            }

            if (line.Heading is { } tool)
            {
                var activity = new ChatToolUsage(tool, update.Text?.Length ?? 0, failed);
                _usage.SetTool((turn, id), activity);
            }

            if (failed)
                line.PanelOnly = false;

            if (!string.IsNullOrWhiteSpace(text))
            {
                line.Content.Append("\n\n");
            }
        }
        else if (line.Content.Length == 2 && IsPlanTool(line.Heading) && line.Content.ToString() == "{}")
        {
            line.Content.Clear();
        }

        line.Content.Append(text);
        if (update.Finished && line.Tool is { } finishedTool)
        {
            if (update.Images is { Images.Count: > 0 } gallery)
            {
                finishedTool.GalleryImages = true;
                SetToolImages(turn, id, gallery.Images);
            }
            else if (update.Images is null)
            {
                AddToolImages(turn, finishedTool);
            }
        }

        _updatedRows.Add(_toolRows[line]);
        for (var owner = line; _nested.TryGetValue(owner, out var parent);)
        {
            if (parent.Tool is { } parentCall)
            {
                parentCall.Revision++;
            }

            owner = parent;
        }
        if (turn == _currentTurn && firstCompletion && !failed && line.Heading is "Plan" && !string.IsNullOrWhiteSpace(update.Text))
        {
            LatestPlan = update.Text;
            LatestPlanIsModeResponse = false;
            _explicitPlanTurn = turn;
            HidePlanText(turn, update.Text);
        }
    }

    internal string? ImageCapturePath(Guid turn, ToolCompleted completed)
    {
        if (completed.IsError || !_tools.TryGetValue((turn, completed.CallId), out var line) || line.Tool is not { } call)
        {
            return null;
        }

        var result = ToolResultContent.Parse(completed.Result);
        return result.Images.Count == 0 ? ImagePath(call, completed.Result) : null;
    }

    internal void CaptureImage(Guid turn, string callId, AttachmentPreview image)
    {
        if (!_tools.ContainsKey((turn, callId)))
        {
            return;
        }

        var origin = ToolClassifier.DisplayName(_tools[(turn, callId)].Tool!.Name);
        var snapshot = image with { Origin = origin };
        _capturedImages[(turn, callId)] = snapshot;
        SetToolImages(turn, callId, [snapshot]);
    }

    private void RestoreCapturedImage(Guid turn, (string CallId, string Payload) saved)
    {
        if (saved.Payload.Length > 12_000_000)
        {
            return;
        }

        try
        {
            var image = JsonSerializer.Deserialize<AttachmentPreview>(saved.Payload);
            if (image is { ImageData.Length: > 0 and <= AttachmentPreview.MaximumImageBytes } && _tools.ContainsKey((turn, saved.CallId)))
            {
                _capturedImages[(turn, saved.CallId)] = image;
                SetToolImages(turn, saved.CallId, [image]);
            }
        }
        catch (JsonException)
        {
        }
    }

    private void AddToolImages(Guid turn, ChatToolCall call)
    {
        var content = ToolResultContent.Parse(call.Result);
        var origin = ToolClassifier.DisplayName(call.Name);
        var path = ImagePath(call);
        if (content.Images.Count == 0)
        {
            if (path is not null && call.Status == ToolRunStatus.Done && !_capturedImages.ContainsKey((turn, call.Id)))
            {
                var unavailable = new AttachmentPreview(Path.GetFileName(path)) { Origin = origin };
                SetToolImages(turn, call.Id, [unavailable]);
            }

            return;
        }

        var images = new AttachmentPreview[content.Images.Count];
        for (var index = 0; index < images.Length; index++)
        {
            var name = path is not null && images.Length == 1 ? Path.GetFileName(path) : string.Empty;
            var bytes = AttachmentPreview.Decode(content.Images[index].Data);
            images[index] = new AttachmentPreview(name) { ImageData = bytes, Origin = origin };
        }

        SetToolImages(turn, call.Id, images);
    }

    private void RestoreToolImages(Guid turn, string call, IReadOnlyList<AttachmentPreview> restored)
    {
        if (!_turnImages.TryGetValue(turn, out var results) || !results.TryGetValue(call, out var previous))
        {
            SetToolImages(turn, call, restored);
            return;
        }

        var available = new Dictionary<string, AttachmentPreview>(StringComparer.Ordinal);
        for (var index = 0; index < previous.Count; index++)
        {
            var image = previous[index];
            if (image.AssetId is { } id && image.Storage is not null && !image.Unavailable)
            {
                available.TryAdd(id, image);
            }
        }

        var images = new AttachmentPreview[restored.Count];
        for (var index = 0; index < restored.Count; index++)
        {
            var image = restored[index];
            images[index] = image.AssetId is { } id && available.TryGetValue(id, out var recovered)
                ? recovered with { Name = image.Name, Origin = image.Origin }
                : image;
        }

        SetToolImages(turn, call, images);
    }

    private void SetToolImages(Guid turn, string call, IReadOnlyList<AttachmentPreview> images)
    {
        if (!_turnImages.TryGetValue(turn, out var results))
        {
            results = new Dictionary<string, IReadOnlyList<AttachmentPreview>>(StringComparer.Ordinal);
            _turnImages.Add(turn, results);
        }

        results[call] = images;
        if (!_imageRows.TryGetValue(turn, out var row))
        {
            row = _lines.Count;
            _imageRows.Add(turn, row);
            var gallery = new ChatLine("SpeakerImages") { TurnId = turn };
            _lines.Add(gallery);
            _response = null;
        }

        _lines[row].Attachments = results.Values.SelectMany(value => value)
            .Select((image, index) => string.IsNullOrEmpty(image.Name) ? image with { Name = UiText.Format("ChatImageNumber", index + 1) } : image).ToArray();
        _updatedRows.Add(row);
    }

    private static string? ImagePath(ChatToolCall call, string? result = null) =>
        ChatImageCapture.ImagePath(call.Name, call.Arguments.ToString(), result ?? call.Result);

    private static bool IsPlanTool(string? name) => name is "TodoWrite" or "update_plan" or "update_chat_plan" or "ExitPlanMode";

    private void ReadApprovalPlan(Guid turn, string? json)
    {
        if (turn == _currentTurn && ToolPlan.Parse(json)?.Markdown is { } markdown && !string.IsNullOrWhiteSpace(markdown))
        {
            LatestPlan = markdown;
            LatestPlanIsModeResponse = false;
            _explicitPlanTurn = _currentTurn;
            HidePlanText(turn, markdown);
        }
    }

    private void ReadPlan(string? json)
    {
        var plan = ToolPlan.Parse(json);
        if (plan?.Markdown is { } markdown && !string.IsNullOrWhiteSpace(markdown))
        {
            LatestPlan = markdown;
            LatestPlanIsModeResponse = false;
            _explicitPlanTurn = _currentTurn;
        }
        else if (plan?.Items is { } items)
        {
            var steps = new ChatTodo[items.Count];
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                var status = ChatTodo.ReadStatus(item.Status);
                steps[index] = new ChatTodo(item.Text, status, item.ActiveForm);
            }

            SetTodos(steps, plan.Explanation);
        }
    }

    private void SetTodos(IReadOnlyList<ChatTodo> steps, string? explanation)
    {
        if (!Todos.SequenceEqual(steps))
        {
            Todos = steps;
            _todoTurn = _currentTurn;
            TodoRevision++;
        }

        if (_explicitPlanTurn is not null)
            return;
        LatestPlanIsModeResponse = false;
        var checklist = string.Join("\n", steps.Select(step =>
            (step.Status == ChatTodoStatus.Completed ? "- [x] " : "- [ ] ") + step.Text));
        LatestPlan = string.IsNullOrWhiteSpace(explanation) ? checklist : explanation + "\n\n" + checklist;
    }

    private void ForgetClaudeTaskIdentity()
    {
        if (!Todos.Any(todo => todo.ClaudeTaskId is not null))
            return;
        Todos = [];
        if (_explicitPlanTurn is null)
            LatestPlan = null;
        TodoRevision++;
    }

    private void NoteBackendSession(Guid turn, string? id)
    {
        if (BackendSessionId is { } previous && !string.IsNullOrWhiteSpace(id) && previous != id)
            ForgetClaudeTaskIdentity();
        _backendTurn = turn;
        _backendCandidate = id;
    }

    private void StageModeResponse(Guid turn, string text)
    {
        if (turn == _currentTurn && !string.IsNullOrWhiteSpace(text))
            _pendingModeResponse = (turn, text);
    }

    private void HidePlanText(Guid turn, string? plan)
    {
        if (string.IsNullOrWhiteSpace(plan))
            return;

        for (var index = _lines.Count - 1; index >= 0; index--)
        {
            var line = _lines[index];
            if (line.TurnId != turn)
                break;
            if (line.Label == "SpeakerParley" && line.Content.ToString().Trim() == plan.Trim())
            {
                line.PanelOnly = true;
                _updatedRows.Add(index);
                break;
            }
        }
    }

    private void Finish(Guid turn, bool succeeded)
    {
        if (_pendingModeResponse is { } pending && pending.Turn == turn)
        {
            _pendingModeResponse = null;
            if (succeeded && turn == _currentTurn && _explicitPlanTurn != turn)
            {
                LatestPlan = pending.Text;
                LatestPlanIsModeResponse = true;
                _explicitPlanTurn = turn;
                HidePlanText(turn, pending.Text);
            }
        }

        if (HoldPlanResponse && turn == _currentTurn)
        {
            HoldPlanResponse = false;
            for (var index = _lines.Count - 1; index >= 0 && _lines[index].TurnId == turn; index--)
            {
                var line = _lines[index];
                if (line.Label != "SpeakerParley" || !line.PanelOnly)
                    continue;
                line.PanelOnly = succeeded && _explicitPlanTurn == turn && line.Content.ToString().Trim() == LatestPlan?.Trim();
                _updatedRows.Add(index);
            }
        }

        if (succeeded && turn == _backendTurn && !string.IsNullOrWhiteSpace(_backendCandidate))
        {
            BackendSessionId = _backendCandidate;
        }

        if (succeeded && turn == _currentTurn && _prompt is { } prompt && _reply.Length != 0)
        {
            _completed.Add((turn, prompt, _reply.ToString()));
            if (_completed.Count > 50)
            {
                _completed.RemoveAt(0);
            }
        }

        if (turn == _currentTurn)
        {
            _pendingPrompt = null;
            _pendingFiles = [];
            HasIncompleteTurn = false;
            Progress = null;
        }

        foreach (var pair in _tools)
        {
            if (pair.Key.Turn == turn && pair.Value.Tool is { Status: ToolRunStatus.Running } call && !_backgroundTools.Contains(pair.Key.Id))
            {
                call.Status = ToolRunStatus.Stopped;
                call.Revision++;
                _updatedRows.Add(_toolRows[pair.Value]);
            }
        }

        EndThinking();
        _response = null;
    }
}
