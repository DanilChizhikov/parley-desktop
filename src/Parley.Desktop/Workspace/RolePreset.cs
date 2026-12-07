namespace Parley.Desktop.Workspace;

internal sealed record RolePreset(string Name, string Description, string Instructions)
{
    public string PreferredProvider { get; init; } = "current";
    public string Model { get; init; } = "current";
    public RoleHandoffMode HandoffMode { get; init; } = RoleHandoffMode.AskApproval;
    public IReadOnlyList<string> AllowedTargets { get; init; } = [];
    public bool BuiltIn { get; init; }

    internal (BackendProfile? Profile, string? Error) ResolveProfile(BackendProfile current, IReadOnlyList<BackendProfile> profiles)
    {
        var profile = current;
        if (!PreferredProvider.Equals("current", StringComparison.Ordinal))
        {
            var matches = profiles.Where(MatchesProvider).Take(2).ToArray();
            if (matches.Length != 1)
            {
                return (null, matches.Length == 0 ? "RoleProviderUnavailable" : "RoleProviderAmbiguous");
            }

            profile = matches[0].SameAccount(current) ? current : matches[0];
        }

        var model = Model == "current" ? profile.Model : Model;
        if (string.IsNullOrWhiteSpace(model) && !BuiltIn)
        {
            return (null, "RoleModelRequired");
        }

        return (profile with { Model = model }, null);
    }

    private bool MatchesProvider(BackendProfile profile)
    {
        if (string.Equals(PreferredProvider, profile.Name, StringComparison.OrdinalIgnoreCase) ||
            Guid.TryParse(PreferredProvider, out var id) && id == profile.Id)
        {
            return true;
        }

        return PreferredProvider switch
        {
            "claude" => profile.Kind == BackendKind.Claude,
            "codex" => profile.Kind == BackendKind.Codex,
            "local" => profile.Kind == BackendKind.OpenAi,
            _ => false
        };
    }
}
