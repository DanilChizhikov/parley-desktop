using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.PersonalDot.Views;

internal static class DotStatusPresentation
{
    internal static string For(DotConversation conversation)
    {
        var request = conversation.Messages.LastOrDefault(message => message.Role == DotMessageRole.User);
        if (request is null)
            return "Ready";
        if (conversation.RelayMode && request.Delivery == DotDeliveryStatus.ReplyReceived) return "ReplyReceived";
        if (conversation.LatestReport is { } report && report.RequestId == request.RequestId)
            return report.Status switch
            {
                DotReportStatus.Pending => "TaskQueued",
                DotReportStatus.Failed => "RelayTaskFailed",
                DotReportStatus.Ack => "Acknowledged",
                DotReportStatus.Working => "Working",
                DotReportStatus.Question => "NeedsInput",
                DotReportStatus.Completed => "Completed",
                DotReportStatus.Blocked => "Blocked",
                _ => "Ready",
            };
        if (conversation.Messages.Any(message => message.Role == DotMessageRole.Dot && message.RequestId == request.RequestId))
            return "ReplyReceived";
        if (request.UncertaintyAbandoned && request.Delivery is DotDeliveryStatus.Sending or DotDeliveryStatus.Uncertain)
            return "UncertaintySetAside";
        return request.Delivery switch
        {
            DotDeliveryStatus.Queued => "Queued",
            DotDeliveryStatus.Sending => "Sending",
            DotDeliveryStatus.Accepted => "AwaitingReply",
            DotDeliveryStatus.ReplyReceived => "ReplyReceived",
            DotDeliveryStatus.Rejected => "Rejected",
            DotDeliveryStatus.Uncertain => "Uncertain",
            _ => "Ready",
        };
    }

    internal static string Connection(string expectedIdentity, DotWorkspaceState state, DotConnectionResult result)
    {
        if (!string.Equals(expectedIdentity, DotWorkspaceRules.DraftIdentity(state), StringComparison.Ordinal))
            return "MailConnectionChanged";
        if (result.Connected && state.ConnectionVerified)
            return "ConnectionVerified";
        return !result.Connected && result.Detail is { } detail && DotConnectionDiagnostics.IsFailureKey(detail)
            ? detail : "MailConnectionTestFailed";
    }

    internal static string Tone(string status) => status switch
    {
        "Working" or "Sending" or "AwaitingReply" => "working",
        "Acknowledged" or "Queued" => "info",
        "Blocked" or "NeedsInput" or "Uncertain" or "UncertaintySetAside" => "warning",
        "Completed" or "ReplyReceived" => "success",
        "Rejected" or "RelayTaskFailed" => "danger",
        _ => "muted",
    };
}
