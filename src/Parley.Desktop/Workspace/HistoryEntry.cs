namespace Parley.Desktop.Workspace;

internal sealed record HistoryEntry(WorkspaceProject Project, SavedSession Session)
{
    internal string Title => CommandPaletteIndex.SessionLabel(Session);
    internal string Detail => $"{Project.Name} · {Session.Profile.DisplayName} · {Session.CreatedAt.ToLocalTime():g}";

    internal static HistoryEntry[] Search(IReadOnlyList<WorkspaceProject> projects, string? query)
    {
        var term = query?.Trim();
        return projects.SelectMany(project => project.Sessions.Select(session => new HistoryEntry(project, session)))
            .Where(row => string.IsNullOrEmpty(term) || row.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                row.Detail.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(row => row.Session.CreatedAt)
            .ToArray();
    }
}
