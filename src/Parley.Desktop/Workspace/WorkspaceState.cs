namespace Parley.Desktop.Workspace;

internal sealed record WorkspaceState
{
    public IReadOnlyList<WorkspaceProject> Projects { get; init; } = [];
    public string? SelectedProject { get; init; }
    public WorkspacePreferences Preferences { get; init; } = new();
    public IReadOnlyList<BackendProfile> BackendProfiles { get; init; } = [];
    public IReadOnlyDictionary<string, ModelChoice> LastModels { get; init; } = new Dictionary<string, ModelChoice>();
    public IReadOnlyDictionary<string, ChatOptions> ChatPresets { get; init; } = new Dictionary<string, ChatOptions>();
    public string? DefaultPreset { get; init; }
    public ChatOptions DefaultChatOptions { get; init; } = new();

    internal BackendProfile LastChoice(BackendProfile profile)
    {
        var key = ModelChoice.Key(profile);
        return LastModels.TryGetValue(key, out var saved) ? profile with { Model = saved.Model, Effort = saved.Effort } : profile;
    }

    internal WorkspaceState Remember(BackendProfile profile)
    {
        var key = ModelChoice.Key(profile);
        var choices = new Dictionary<string, ModelChoice>(LastModels)
        {
            [key] = new ModelChoice(profile.Model, profile.Effort)
        };
        return this with { LastModels = choices };
    }

    internal ChatOptions DefaultsFor(WorkspaceProject? project)
    {
        if (project is null || project.DisabledProjectServers.Count == 0)
        {
            return DefaultChatOptions;
        }

        var disabled = DefaultChatOptions.DisabledServers.Union(project.DisabledProjectServers, StringComparer.Ordinal).ToArray();
        return DefaultChatOptions with { DisabledServers = disabled };
    }

    internal WorkspaceState WithServerDefaults(string root, IReadOnlyList<string> names, IEnumerable<string> disabled)
    {
        var selection = disabled.ToHashSet(StringComparer.Ordinal);
        var project = Find(root);
        var local = project?.DisabledProjectServers ?? [];
        var globalNames = names.Except(local, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var merged = DefaultChatOptions.DisabledServers.Except(globalNames, StringComparer.Ordinal)
            .Union(globalNames.Where(selection.Contains), StringComparer.Ordinal).ToArray();
        var updated = this with { DefaultChatOptions = DefaultChatOptions with { DisabledServers = merged } };
        if (project == null || local.Count == 0)
        {
            return updated;
        }

        var retained = local.Where(name => !names.Contains(name, StringComparer.Ordinal) || selection.Contains(name)).ToArray();
        var changed = project with { DisabledProjectServers = retained };
        return updated.Put(changed);
    }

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
