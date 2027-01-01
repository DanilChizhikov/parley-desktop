using Avalonia.Controls;
using Parley.Core;
using Parley.Desktop.Chat;
using Parley.Desktop.Chat.Cards;
using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Shell;
using Parley.Desktop.Workspace;

namespace Parley.Desktop;

public sealed partial class MainWindow
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ChatTranscript, PlanReviewCard> _responseActions = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ChatTranscript, PresentedPlan> _presentedPlans = new();

    private sealed record PresentedPlan(Guid Turn, string? Call);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ChatTranscript, ProposalReviewCard> _proposals = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PendingApproval, PlanReviewCard> _blockedProposalActions = new();

    private static string? ReviewText(ProjectChat chat)
    {
        if (chat.Approval is { Call.IsPlanReview: true } pending)
            return ToolArguments.Parse(pending.Call.ArgumentsJson)?.Text("plan") ?? pending.Call.ArgumentsJson;

        return chat.Transcript.LatestPlan;
    }

    private static bool HasPlanReview(ProjectChat? chat) =>
        chat?.Approval is { Call.IsPlanReview: true } || chat?.HasResponseReview == true;

    private void PresentPlanReview(ProjectChat? chat)
    {
        if (chat is null || !HasPlanReview(chat) || !WorkspaceView.IsVisible || AgentGraphHost.IsVisible)
            return;

        var pending = chat.Approval;
        var turn = pending?.TurnId ?? chat.ResponseReviewTurn!.Value;
        if (_presentedPlans.TryGetValue(chat.Transcript, out var previous) && previous.Turn == turn && previous.Call == pending?.Call.Id)
            return;

        var key = new PresentedPlan(turn, pending?.Call.Id);
        _presentedPlans.AddOrUpdate(chat.Transcript, key);
        PrepareProposals(chat, pending, turn);
        DetailsTabs.Select(ChatDetailsSection.Plan, notify: false);
        ChatDetailsSearch.Text = null;
        ChatDetailsScroll.Offset = default;
        _detailsRequested = true;
        if (Bounds.Width is > 0 and < 920 && !_sidebarCollapsed)
            SetSidebarCollapsed(true);
    }

    private void PrepareProposals(ProjectChat chat, PendingApproval? pending, Guid turn)
    {
        var transcript = chat.Transcript;
        if (chat.Session.Options.Planning != PlanningStyle.ProposalReview || ReviewText(chat) is not { } text ||
            pending is null && !chat.HasActualResponseReview)
        {
            _proposals.Remove(transcript);
            return;
        }
        var key = new ProposalReviewKey(turn, pending?.Call.Id, chat.Session.Profile);
        var round = chat.ProposalReview.Present(key, text);
        if (_proposals.TryGetValue(transcript, out var previous) && previous.Key == key && ReferenceEquals(previous.Round, round))
            return;
        _proposals.Remove(transcript);
        if (round is null)
            return;

        var card = new ProposalReviewCard(round, (message, finish) =>
        {
            if (!ReferenceEquals(Chat, chat) || !HasPlanReview(chat) || chat.Approval != pending ||
                pending is not null && (pending.TurnId != turn || pending.Decision is not null) ||
                pending is null && chat.ResponseReviewTurn != turn)
                return false;
            var feedbackToken = chat.ProposalReview.BeginFeedback(key, round, (message, finish));
            if (feedbackToken is not { } token)
                return false;
            if (pending is not null)
            {
                var feedback = new ApprovalDecision(false, Message: message);
                pending.Respond(feedback);
                if (pending.Decision is { Allowed: false } decision && decision.Message == message)
                    return true;
            }
            else
            {
                var next = new ChatSubmission(message, chat.Session.Profile, PermissionMode.Plan)
                {
                    Options = chat.Session.Options, PresentationPrompt = "Review proposal decisions", ProposalFeedbackToken = token
                };
                if (chat.StartReviewedResponse(turn, next, _lifetime.Token))
                    return true;
            }
            chat.ProposalReview.RejectFeedback(token);
            return false;
        }, () =>
        {
            if (!ReferenceEquals(Chat, chat) || chat.Approval != pending || !HasPlanReview(chat))
                return;
            if (pending is not null && pending.Decision is null)
            {
                if (chat.DiscardNativeProposalReview(pending))
                    _proposals.Remove(transcript);
            }
            else if (pending is null && chat.ResponseReviewTurn == turn)
            {
                _proposals.Remove(transcript);
                chat.DiscardResponseReview(turn);
            }
        }) { Key = key };
        _proposals.Add(transcript, card);
    }

    private void RenderPlanActions(ProjectChat chat)
    {
        if (!HasPlanReview(chat))
            return;

        var pending = chat.Approval;
        var reviewTurn = pending?.TurnId ?? chat.ResponseReviewTurn!.Value;
        PrepareProposals(chat, pending, reviewTurn);
        Control actions;
        if (_proposals.TryGetValue(chat.Transcript, out var proposals))
        {
            actions = proposals.Footer;
        }
        else if (chat.Approval is { } approval)
        {
            var key = new ProposalReviewKey(approval.TurnId, approval.Call.Id, chat.Session.Profile);
            if (approval.Call.IsPlanReview && chat.ProposalReview.BlocksOutbox && !chat.ProposalReview.CanApprove(key))
            {
                if (!_blockedProposalActions.TryGetValue(approval, out var blocked))
                {
                    var context = new RequestCardContext(chat.WorkingDirectory, false);
                    blocked = new PlanReviewCard((decision, _) =>
                    {
                        if (!ReferenceEquals(Chat, chat) || chat.Approval != approval || approval.Decision is not null || decision.Allowed)
                            return;
                        var message = string.IsNullOrWhiteSpace(decision.Message) ? "Return a valid proposal round before requesting final approval." : decision.Message;
                        var token = chat.ProposalReview.BeginRecoveryFeedback(key, message);
                        if (token is not null)
                            approval.Respond(new ApprovalDecision(false, Message: message));
                    }, context, () =>
                    {
                        if (ReferenceEquals(Chat, chat) && chat.Approval == approval && approval.Decision is null)
                        {
                            chat.DiscardNativeProposalReview(approval);
                        }
                    }, false);
                    _blockedProposalActions.Add(approval, blocked);
                }
                actions = blocked;
            }
            else
            {
                if (!_requestCards.TryGetValue(approval, out var cached))
            {
                var context = RequestContextFor(chat);
                var card = RequestCards.Create(approval, context);
                cached = Tuple.Create(card.Card, card.Tone);
                _requestCards.Add(approval, cached);
            }

                actions = cached.Item1;
            }
        }
        else
        {
            var transcript = chat.Transcript;
            var turn = chat.ResponseReviewTurn!.Value;
            if (!_responseActions.TryGetValue(transcript, out var card) || !Equals(card.Tag, (turn, chat.CanApproveResponseReview)))
            {
                var context = new RequestCardContext(chat.WorkingDirectory, false);
                card = new PlanReviewCard((decision, mode) =>
                {
                    if (!ReferenceEquals(Chat, chat) || chat.ResponseReviewTurn != turn || !HasPlanReview(chat))
                        return;

                    var prompt = decision.Allowed ? "Implement the plan." : decision.Message;
                    if (string.IsNullOrWhiteSpace(prompt))
                        prompt = "Revise the plan and present it for approval.";
                    var submission = new ChatSubmission(prompt, chat.Session.Profile, mode ?? PermissionMode.Plan)
                    {
                        Options = chat.Session.Options
                    };
                    _responseActions.Remove(transcript);
                    chat.StartReviewedResponse(turn, submission, _lifetime.Token);
                }, context, () =>
                {
                    if (!ReferenceEquals(Chat, chat))
                        return;
                    _responseActions.Remove(transcript);
                    chat.DiscardResponseReview(turn);
                }, chat.CanApproveResponseReview) { Tag = (turn, chat.CanApproveResponseReview) };
                _responseActions.AddOrUpdate(transcript, card);
            }

            actions = card;
        }

        if (PlanActions.Children.FirstOrDefault() != actions)
        {
            PlanActions.Children.Clear();
            PlanActions.Children.Add(actions);
        }
        PlanActions.IsVisible = true;
    }
}
