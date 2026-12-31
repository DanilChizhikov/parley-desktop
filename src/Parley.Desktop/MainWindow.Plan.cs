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
        var turn = pending?.TurnId ?? chat.Transcript.ReviewableResponse!.Value;
        if (_presentedPlans.TryGetValue(chat.Transcript, out var previous) && previous.Turn == turn && previous.Call == pending?.Call.Id)
            return;

        var key = new PresentedPlan(turn, pending?.Call.Id);
        _presentedPlans.AddOrUpdate(chat.Transcript, key);
        DetailsTabs.Select(ChatDetailsSection.Plan, notify: false);
        ChatDetailsSearch.Text = null;
        ChatDetailsScroll.Offset = default;
        _detailsRequested = true;
        if (Bounds.Width is > 0 and < 920 && !_sidebarCollapsed)
            SetSidebarCollapsed(true);
    }

    private void RenderPlanActions(ProjectChat chat)
    {
        if (!HasPlanReview(chat))
            return;

        Control actions;
        if (chat.Approval is { } approval)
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
        else
        {
            var transcript = chat.Transcript;
            var turn = transcript.ReviewableResponse!.Value;
            if (!_responseActions.TryGetValue(transcript, out var card) || !Equals(card.Tag, turn))
            {
                var context = new RequestCardContext(chat.WorkingDirectory, false);
                card = new PlanReviewCard((decision, mode) =>
                {
                    if (!ReferenceEquals(Chat, chat) || chat.Transcript.ReviewableResponse != turn || !HasPlanReview(chat))
                        return;

                    var prompt = decision.Allowed ? "Implement the plan." : decision.Message;
                    if (string.IsNullOrWhiteSpace(prompt))
                        prompt = "Revise the plan and present it for approval.";
                    var submission = new ChatSubmission(prompt, chat.Session.Profile, mode ?? PermissionMode.Plan)
                    {
                        Options = chat.Session.Options
                    };
                    chat.Start(submission, _lifetime.Token);
                }, context) { Tag = turn };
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
