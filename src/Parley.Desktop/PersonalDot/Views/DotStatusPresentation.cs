namespace Parley.Desktop.PersonalDot.Views;

internal static class DotStatusPresentation
{
    internal static string For(DotConversation conversation)
    {
        var request = conversation.Messages.LastOrDefault(message => message.Role == DotMessageRole.User);
        if (request is null)
            return "Ready";
        if (conversation.LatestReport is { } report && report.RequestId == request.RequestId)
            return report.Status switch
            {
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
            DotDeliveryStatus.Rejected => "Rejected",
            DotDeliveryStatus.Uncertain => "Uncertain",
            _ => "Ready",
        };
    }

    internal static string Tone(string status) => status switch
    {
        "Working" or "Sending" or "Acknowledged" or "AwaitingReply" or "Queued" => "info",
        "Blocked" or "NeedsInput" or "Uncertain" or "UncertaintySetAside" => "warning",
        "Completed" or "ReplyReceived" => "success",
        "Rejected" => "danger",
        _ => "muted",
    };
}
