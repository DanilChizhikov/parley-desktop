using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat;

internal sealed class ChatTranscript
{
    private readonly List<ChatLine> _lines = [];
    private Guid _textTurn;
    private ChatLine? _response;
    private Guid _backendTurn;
    private string? _backendCandidate;

    internal IReadOnlyList<ChatLine> Lines => _lines;
    internal string? BackendSessionId { get; private set; }
    internal long HistoryPosition { get; private set; }

    internal void Restore(SessionHistoryEntry entry)
    {
        HistoryPosition = entry.Position;
        var record = entry.Record;
        switch (record.Kind)
        {
            case "turn_started":
                Add("SpeakerUser", record.Prompt);
                break;
            case "text":
                AddText(record.TurnId, record.Text);
                break;
            case "notice":
                Add("SpeakerNotice", record.Text);
                break;
            case "error":
                Add("SpeakerError", ErrorMessage(record.Code));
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

    internal void Publish(SessionEvent message)
    {
        switch (message)
        {
            case BackendEventReceived { Event: TextDelta text }:
                AddText(message.TurnId, text.Text);
                break;
            case BackendEventReceived { Event: BackendNotice notice }:
                Add("SpeakerNotice", notice.Message);
                break;
            case BackendEventReceived { Event: BackendSessionStarted { IsPending: false } started }:
                NoteBackendSession(message.TurnId, started.BackendSessionId);
                break;
            case TurnFinished finished:
                Finish(message.TurnId, finished.Status == TurnStatus.Completed);
                if (finished.Status is TurnStatus.Failed or TurnStatus.RateLimited or TurnStatus.TimedOut)
                {
                    Add("SpeakerError", ErrorMessage(finished.ErrorCode));
                }
                break;
        }
    }

    internal void Add(string label, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var line = new ChatLine(label);
        line.Content.Append(text);
        _lines.Add(line);
        _response = null;
    }

    internal static string ErrorMessage(string? code) => code switch
    {
        "claude_cli_not_found" => UiText.Get("ClaudeCliMissing"),
        "codex_cli_not_found" => UiText.Get("CodexCliMissing"),
        "claude_auth_required" => UiText.Get("ClaudeNeedsLogin"),
        "codex_auth_required" => UiText.Get("CodexNeedsLogin"),
        "openai_secret_unavailable" => UiText.Get("OpenAiCredentialsMissing"),
        "worktree_unavailable" => UiText.Get("WorktreeUnavailable"),
        "worktree_busy" => UiText.Get("WorktreeBusy"),
        null or "" => UiText.Get("TurnFailed"),
        _ => UiText.Format("TurnErrorCode", code)
    };

    private void AddText(Guid turn, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (_response is null || _textTurn != turn)
        {
            _response = new ChatLine("SpeakerParley");
            _lines.Add(_response);
            _textTurn = turn;
        }

        _response.Content.Append(text);
    }

    private void NoteBackendSession(Guid turn, string? id)
    {
        _backendTurn = turn;
        _backendCandidate = id;
    }

    private void Finish(Guid turn, bool succeeded)
    {
        if (succeeded && turn == _backendTurn && !string.IsNullOrWhiteSpace(_backendCandidate))
        {
            BackendSessionId = _backendCandidate;
        }

        _response = null;
    }
}
