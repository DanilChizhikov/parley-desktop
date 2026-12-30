namespace Parley.Desktop.PersonalDot.Views;

internal static class DotGraphReportPresentation
{
    internal static bool SameTasks(IReadOnlyList<DotTaskReport> previous, IReadOnlyList<DotTaskReport> current)
    {
        if (ReferenceEquals(previous, current))
            return true;
        if (previous.Count != current.Count)
            return false;
        var byId = previous.ToDictionary(task => task.TaskId, StringComparer.Ordinal);
        for (var index = 0; index < current.Count; index++)
        {
            var task = current[index];
            if (!byId.TryGetValue(task.TaskId, out var prior) || prior.Title != task.Title || prior.Agent != task.Agent ||
                prior.Model != task.Model || prior.Notes != task.Notes || prior.State != task.State || prior.ReportedParent != task.ReportedParent ||
                prior.DependsOn.Count != task.DependsOn.Count || !SameDependencies(prior.DependsOn, task.DependsOn))
                return false;
        }
        return true;
    }

    internal static bool IsWorking(string state) => state is "running" or "review";

    internal static (string Label, string Tone) TaskStatus(string state) => state switch
    {
        "running" => (DotUi.Text("GraphRunning"), "working"),
        "review" => (DotUi.Text("GraphReviewing"), "warning"),
        "completed" or "done" => (DotUi.Text("GraphTaskCompleted"), "success"),
        "blocked" => (DotUi.Text("GraphTaskBlocked"), "danger"),
        "failed" => (DotUi.Text("RelayTaskFailed"), "danger"),
        "queued" => (DotUi.Text("GraphTaskQueued"), "muted"),
        "waiting" => (DotUi.Text("GraphTaskWaiting"), "muted"),
        "retired" => (DotUi.Text("GraphTaskRetired"), "muted"),
        _ => (DotUi.Text("NotReported"), "muted"),
    };

    internal static (string Label, string Tone) RootStatus(DotReportStatus? status) => status switch
    {
        DotReportStatus.Pending => (DotUi.Text("TaskQueued"), "muted"),
        DotReportStatus.Failed => (DotUi.Text("RelayTaskFailed"), "danger"),
        DotReportStatus.Ack => (DotUi.Text("Acknowledged"), "info"),
        DotReportStatus.Working => (DotUi.Text("GraphRunning"), "working"),
        DotReportStatus.Question => (DotUi.Text("NeedsInput"), "warning"),
        DotReportStatus.Completed => (DotUi.Text("GraphTaskCompleted"), "success"),
        DotReportStatus.Blocked => (DotUi.Text("GraphTaskBlocked"), "danger"),
        _ => (DotUi.Text("NotReported"), "muted"),
    };

    private static bool SameDependencies(IReadOnlyList<string> left, IReadOnlyList<string> right) =>
        left.SequenceEqual(right, StringComparer.Ordinal) || left.ToHashSet(StringComparer.Ordinal).SetEquals(right);
}
