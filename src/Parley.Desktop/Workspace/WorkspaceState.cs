namespace Parley.Desktop.Workspace;

internal sealed record WorkspaceState
{
    public IReadOnlyList<WorkspaceProject> Projects { get; init; } = [];
    public string? SelectedProject { get; init; }

    public WorkspaceProject? Find(string path) =>
        Projects.FirstOrDefault(project => WorkspacePaths.Equal(project.Root, path));

    public WorkspaceState Put(WorkspaceProject project)
    {
        var projects = Projects.ToList();
        var index = projects.FindIndex(item => WorkspacePaths.Equal(item.Root, project.Root));
        if (index < 0)
        {
            projects.Add(project);
        }
        else
        {
            projects[index] = project;
        }

        return this with { Projects = projects };
    }
}
