using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed record ProposalReviewKey(Guid Turn, string? NativeCall, BackendProfile Profile);

internal sealed class ProposalReviewChain
{
    private ProposalReviewKey? _key;
    private ProposalRound? _round;
    private Feedback? _feedback;
    private bool _active;
    private bool _finalReady;
    private Guid? _recoveryTurn;
    private int _overflow;
    internal bool BlocksOutbox => _active;
    internal bool BlocksFinalApproval => _active && !_finalReady;
    internal Guid? RecoveryTurn => _active ? _recoveryTurn : null;
    internal bool CanApprove(ProposalReviewKey key) => _active && _finalReady && _key == key && _overflow == 0;

    internal ProposalRound? Present(ProposalReviewKey key, string text)
    {
        if (_key == key)
            return _round;
        _active = true;
        _recoveryTurn = key.Turn;
        var expected = _feedback;
        var carry = expected is not null && expected.Source.Profile == key.Profile &&
            (expected.Started && expected.Source.Turn != key.Turn ||
             !expected.Started && expected.Source.NativeCall is not null && expected.Source.Turn == key.Turn && key.NativeCall != expected.Source.NativeCall)
            ? _round : null;
        var parsed = ProposalRound.Parse(text, carry);
        _finalReady = parsed is null && carry is not null && expected is { FinalRequested: true } && carry.CanFinish &&
            _overflow == 0 && !ProposalRound.LooksLikeProposal(text) && !string.IsNullOrWhiteSpace(text);
        if (parsed is null && carry is not null && !_finalReady)
            parsed = carry;
        if (parsed is not null)
        {
            _overflow = Math.Max(_overflow, parsed.Overflow);
            parsed = parsed.WithOverflow(_overflow);
        }
        _key = key;
        _round = parsed;
        _feedback = null;
        return parsed;
    }

    internal Guid? BeginFeedback(ProposalReviewKey key, ProposalRound round, (string Message, bool FinalRequested) feedback)
    {
        if (_key != key || !ReferenceEquals(_round, round) || _feedback is not null || feedback.FinalRequested && (!round.CanFinish || _overflow != 0))
            return null;
        return SetFeedback(key, feedback);
    }

    internal Guid? BeginRecoveryFeedback(ProposalReviewKey key, string message)
    {
        if (!_active || RecoveryTurn != key.Turn || _feedback is not null || _key is not null && _key != key)
            return null;
        _key = key;
        return SetFeedback(key, (message, false));
    }

    private Guid SetFeedback(ProposalReviewKey key, (string Message, bool FinalRequested) feedback)
    {
        _finalReady = false;
        var token = Guid.NewGuid();
        _feedback = new Feedback(token, key, feedback.Message, feedback.FinalRequested, false);
        return token;
    }

    internal void RejectFeedback(Guid token)
    {
        if (_feedback?.Token == token)
            _feedback = null;
    }

    internal bool IsControlledContinuation(ChatSubmission submission) => submission.Continuation && submission.Mode == PermissionMode.Plan &&
        _feedback is { Started: false, Source.NativeCall: not null } feedback && submission.ProposalFeedbackToken == feedback.Token &&
        feedback.Source.Profile == submission.Profile && submission.Options.Planning == PlanningStyle.ProposalReview;

    internal Guid? NativeFollowUpToken(string prompt, BackendProfile profile, PermissionMode mode, bool continuation = false) =>
        _feedback is { Started: false, Source.NativeCall: not null } feedback && feedback.Source.Profile == profile && mode == PermissionMode.Plan &&
        (continuation || feedback.Message == prompt) ? feedback.Token : null;

    internal void BeginSubmission(ChatSubmission submission)
    {
        if (_feedback is { Started: false } feedback && submission.ProposalFeedbackToken == feedback.Token &&
            feedback.Source.Profile == submission.Profile && submission.Mode == PermissionMode.Plan && submission.Options.Planning == PlanningStyle.ProposalReview)
            _feedback = feedback with { Started = true };
        else
            Reset();
        if (submission.Mode == PermissionMode.Plan && submission.Options.Planning == PlanningStyle.ProposalReview)
        {
            _active = true;
            _recoveryTurn ??= Guid.NewGuid();
        }
    }

    internal void NoteTurn(Guid turn)
    {
        if (_active)
            _recoveryTurn = turn;
    }

    internal void Reset()
    {
        _key = null;
        _round = null;
        _feedback = null;
        _finalReady = false;
    }

    internal void Discard()
    {
        Reset();
        _active = false;
        _recoveryTurn = null;
        _overflow = 0;
    }

    private sealed record Feedback(Guid Token, ProposalReviewKey Source, string Message, bool FinalRequested, bool Started);
}
