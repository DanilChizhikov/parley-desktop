namespace Parley.Desktop.Workspace;

internal sealed record WorkspaceState
{
    public IReadOnlyList<WorkspaceProject> Projects { get; init; } = [];
    public string? SelectedProject { get; init; }
    public WorkspacePreferences Preferences { get; init; } = new();
    public IReadOnlyList<BackendProfile> BackendProfiles { get; init; } = [];
    public IReadOnlyDictionary<string, ChatOptions> ChatPresets { get; init; } = new Dictionary<string, ChatOptions>();
    public string? DefaultPreset { get; init; }
    public ChatOptions DefaultChatOptions { get; init; } = new();

    internal IReadOnlyList<BackendProfile> ProfilesFor(WorkspaceProject? project)
    {
        var profiles = BackendProfiles.ToList();
        if (project?.Profile is { Kind: not BackendKind.None } previous &&
            !profiles.Any(profile => profile.SameAccount(previous)))
        {
            profiles.Insert(0, previous);
        }

        BackendKind[] defaults = [BackendKind.Codex, BackendKind.Claude, BackendKind.OpenAi];
        for (var index = 0; index < defaults.Length; index++)
        {
            var kind = defaults[index];
            if (!profiles.Any(profile => profile.Kind == kind))
            {
                profiles.Add(new BackendProfile(kind));
            }
        }

        return profiles;
    }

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

    public WorkspaceState Remove(string root)
    {
        var projects = Projects.Where(project => !WorkspacePaths.Equal(project.Root, root)).ToArray();
        var selected = WorkspacePaths.Equal(SelectedProject, root) ? projects.FirstOrDefault()?.Root : SelectedProject;
        return this with { Projects = projects, SelectedProject = selected };
    }
}
