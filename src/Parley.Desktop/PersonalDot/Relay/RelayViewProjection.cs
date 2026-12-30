using CoreDot = global::Parley.Core.PersonalDot;

namespace Parley.Desktop.PersonalDot.Relay;

internal static class RelayViewProjection
{
    internal static DotConversation Project(RelayConversation row, RelayConfiguration configuration)
    {
        var result = new DotConversation { Id = row.Id, Title = row.Title, UpdatedAt = row.UpdatedAt, RelayMode = true, IsPermanent = row.IsPermanent };
        if (row.State is not { } state) return result;
        var messages = new List<DotMessage>();
        var allEvents = row.Archived.Concat(state.Events).ToArray();
        foreach (var attempt in state.Attempts)
        {
            var id = attempt.Request.Identity.RequestId;
            messages.Add(new DotMessage
            {
                Id = id, RequestId = id, Role = DotMessageRole.User, Text = attempt.Request.Prompt,
                MailboxIdentity = state.Connection.CredentialReference, At = Observed(row, RelayWorkspaceStore.RequestObservation(id)),
                Delivery = attempt.State switch { CoreDot.DotDeliveryState.Uncertain => DotDeliveryStatus.Uncertain,
                    CoreDot.DotDeliveryState.RelayAccepted => DotDeliveryStatus.Accepted, _ => DotDeliveryStatus.ReplyReceived },
            });
            foreach (var item in allEvents.Where(item => item.Identity == attempt.Request.Identity && item.Kind != CoreDot.DotEventKind.Report))
                messages.Add(new DotMessage { Id = item.EventId, RequestId = id, Text = item.Text!, Trust = DotMessageTrust.Authenticated,
                    Role = item.Kind == CoreDot.DotEventKind.Reply ? DotMessageRole.Dot : DotMessageRole.Progress,
                    MailboxIdentity = state.Connection.CredentialReference, At = Observed(row, RelayWorkspaceStore.EventObservation(item.EventId)) });
        }
        var report = allEvents.LastOrDefault(item => item.Identity == state.Current?.Request.Identity && item.Kind == CoreDot.DotEventKind.Report);
        var projected = report?.Report is { } value ? Report(report.Identity.RequestId, value) with { EvidenceId = report.EventId } : null;
        return result with
        {
            Messages = messages, LatestReport = projected, ReportAt = report != null ? Observed(row, RelayWorkspaceStore.EventObservation(report.EventId)) : null,
            ReportTrust = projected != null ? DotMessageTrust.Authenticated : null,
            RelayReadOnly = state.Connection.Revision != configuration.Revision || state.Attempts.Count >= 32 && state.Current?.State == CoreDot.DotDeliveryState.ReplyReceived,
            RelayCanArchive = state.Connection.Revision == configuration.Revision && state.Events.Count > 0
        };
    }

    private static DateTimeOffset Observed(RelayConversation row, string id) => row.ObservedAt[id];
    private static DotReport Report(Guid request, CoreDot.DotTaskReport report)
    {
        var root = report.Nodes.Single(node => node.ParentId is null);
        var tasks = report.Nodes.Where(node => node.ParentId != null).Select(node => new DotTaskReport
        {
            TaskId = node.Id.ToString("N"), Title = node.Label, Agent = "", State = Status(node.Status),
            DependsOn = node.ParentId == root.Id ? [] : [node.ParentId!.Value.ToString("N")],
            ReportedParent = report.Nodes.Single(parent => parent.Id == node.ParentId).Label
        }).ToArray();
        return new DotReport { RequestId = request, Summary = "", RootLabel = root.Label, RootState = Status(root.Status), Tasks = tasks,
            Status = root.Status switch { CoreDot.DotTaskStatus.Pending => DotReportStatus.Pending, CoreDot.DotTaskStatus.Running => DotReportStatus.Working,
                CoreDot.DotTaskStatus.Completed => DotReportStatus.Completed, _ => DotReportStatus.Failed } };
    }
    private static string Status(CoreDot.DotTaskStatus value) => value switch
    { CoreDot.DotTaskStatus.Pending => "queued", CoreDot.DotTaskStatus.Running => "running", CoreDot.DotTaskStatus.Completed => "completed", _ => "failed" };
}
