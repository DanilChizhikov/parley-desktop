namespace Parley.Desktop.PersonalDot.Views;

internal static class DotPreviewFixtures
{
    internal static DotWorkspaceState Create(string screen)
    {
        if (screen == "dot-setup")
            return new DotWorkspaceState();
        var time = DateTimeOffset.Now;
        var request = Guid.NewGuid();
        var status = screen switch
        {
            "dot-question" => DotReportStatus.Question,
            "dot-done" => DotReportStatus.Completed,
            "dot-blocked" => DotReportStatus.Blocked,
            _ => DotReportStatus.Working,
        };
        var tasks = new[]
        {
            new DotTaskReport { TaskId = "layout", Title = "Review layout and spacing", Agent = "layout-worker", State = "completed", Notes = "Checked picker and composer alignment." },
            new DotTaskReport { TaskId = "theme", Title = "Check all themes", Agent = "theme-worker", State = status == DotReportStatus.Completed ? "completed" : "running", Notes = "Comparing dark, light and Dracula." },
            new DotTaskReport { TaskId = "docs", Title = "Check accessibility", Agent = "accessibility-worker", State = "completed" },
            new DotTaskReport { TaskId = "verify", Title = "Independent verification", Agent = "reviewer", State = status == DotReportStatus.Completed ? "completed" : "queued", DependsOn = ["layout", "theme", "docs"] },
            new DotTaskReport { TaskId = "reply", Title = "Return final summary", Agent = "Dot", State = status == DotReportStatus.Completed ? "completed" : "queued", DependsOn = ["verify"] },
        };
        var report = new DotReport { RequestId = request, Status = status,
            Summary = status == DotReportStatus.Completed ? "The independent checks are finished. The report is ready." : "The layout review is complete; theme verification and the final summary are in progress.",
            Tasks = tasks, Question = status == DotReportStatus.Question ? "Should the spacing change apply to all themes?" : null };
        var messages = new[]
        {
            new DotMessage { Id = Guid.NewGuid(), RequestId = request, Role = DotMessageRole.User, Trust = DotMessageTrust.Local,
                At = time.AddMinutes(-7), Delivery = screen == "dot-unknown" ? DotDeliveryStatus.Uncertain : DotDeliveryStatus.Accepted,
                Text = "Review the composer layout, check the themes and report the tasks you delegate." },
            new DotMessage { Id = Guid.NewGuid(), RequestId = request, Role = DotMessageRole.Dot, Trust = DotMessageTrust.Authenticated,
                At = time.AddMinutes(-2), Text = "I have completed the first review and will send the remaining progress as updates." },
        };
        var primary = new DotConversation { Id = Guid.NewGuid(), Title = "Parley · composer review", UpdatedAt = time,
            Messages = screen == "dot-unknown" ? [messages[0]] : messages, LatestReport = screen == "dot-unknown" ? null : report,
            ReportTrust = DotMessageTrust.Authenticated, ReportAt = time };
        return new DotWorkspaceState
        {
            ConnectionVerified = true,
            Settings = new DotConnectionSettings { Enabled = true, Sender = "you@example.com", Recipient = "personal-dot@example.com",
                UserName = "you@example.com", SmtpHost = "smtp.example.com", ImapHost = "imap.example.com" },
            Conversations = [primary, Conversation("AI tools · presentation", time.AddMinutes(-15)),
                Conversation("Personal planning", time.AddDays(-1)), Conversation("Guitar & rehearsal notes", time.AddDays(-1))],
        };
    }

    private static DotConversation Conversation(string title, DateTimeOffset time) =>
        new() { Id = Guid.NewGuid(), Title = title, UpdatedAt = time };
}
