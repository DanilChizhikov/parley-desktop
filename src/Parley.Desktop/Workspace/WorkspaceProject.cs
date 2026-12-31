namespace Parley.Desktop.Workspace;

internal sealed record WorkspaceProject(string Root, BackendProfile Profile)
{
    public Guid? SelectedSession { get; init; }
    public string? DisplayName { get; init; }
    public IReadOnlyList<ProjectFolder> Folders { get; init; } = [];
    internal bool IsMultiFolder => Folders.Count > 0;
    public IReadOnlyList<SavedSession> Sessions { get; init; } = [];
    public IReadOnlyDictionary<Guid, DelegationSnapshot> DelegationHistory { get; init; } = new Dictionary<Guid, DelegationSnapshot>();
    public IReadOnlyDictionary<Guid, Chat.Lead.LeadSnapshot> LeadRuns { get; init; } = new Dictionary<Guid, Chat.Lead.LeadSnapshot>();
    public BackendProfile? DraftProfile { get; init; }
    public PlanningStyle DraftPlanning { get; init; }
    public Parley.Core.PermissionMode DraftMode { get; init; } = Parley.Core.PermissionMode.Manual;
    public string? Draft { get; init; }
    public string? Instructions { get; init; }
    public IReadOnlyList<ToolAllowRule> AllowRules { get; init; } = [];
    public IReadOnlyList<string> DisabledProjectServers { get; init; } = [];
    public string? TrustedSettingsFingerprint { get; init; }
    public string? DismissedSettingsFingerprint { get; init; }

    public string Name
    {
        get
        {
            if (IsMultiFolder && !string.IsNullOrWhiteSpace(DisplayName))
                return DisplayName;
            var name = Path.GetFileName(Root);
            return string.IsNullOrEmpty(name) ? Root : name;
        }
    }

    internal WorkspaceProject ChangeProfile(BackendProfile profile)
    {
        var updated = Sessions.Select(session => UpdateSession(session, profile)).ToArray();
        return this with { Profile = profile, Sessions = updated };
    }

    private static SavedSession UpdateSession(SavedSession session, BackendProfile profile)
    {
        var previous = session.Profile;
        if (previous.Kind != profile.Kind)
        {
            return session;
        }

        if (profile.Kind == BackendKind.OpenAi)
        {
            if (!string.Equals(previous.Endpoint, profile.Endpoint, StringComparison.Ordinal))
            {
                return session;
            }

            profile = previous with { SecretReference = profile.SecretReference };
        }

        return session with { Profile = profile };
    }
}
