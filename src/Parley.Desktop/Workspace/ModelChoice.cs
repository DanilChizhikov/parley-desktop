using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record ModelChoice(string? Model, string? Effort, bool Persistent = false, bool Ultracode = false)
{
    private static readonly string[] ClaudeLevels = ["low", "medium", "high", "xhigh", "max"];
    private static readonly string[] CodexLevels = ["low", "medium", "high"];

    internal static string Key(BackendProfile profile) => $"{profile.Kind}:{profile.Id:D}";

    internal static ModelChoice From(BackendProfile profile) =>
        new(profile.Model, profile.Effort, profile.Persistent, profile.Ultracode);

    internal BackendProfile Apply(BackendProfile profile) =>
        profile with { Model = Model, Effort = Effort, Persistent = Persistent, Ultracode = Ultracode };

    internal static BackendModel? Selected(BackendProfile profile, BackendModelCatalog? catalog)
    {
        var id = profile.Model ?? (profile.Kind == BackendKind.Claude ? "default" : null);
        return catalog?.Models.FirstOrDefault(item => item.Id == id);
    }

    internal static BackendProfile SelectModel(BackendProfile profile, string? model, BackendModelCatalog? catalog)
    {
        if (profile.Model == model)
        {
            return profile;
        }

        var selected = profile with { Model = model };
        return catalog == null ? selected with { Persistent = false, Ultracode = false } : Normalize(selected, catalog);
    }

    internal static IReadOnlyList<string> Levels(BackendProfile profile, BackendModelCatalog? catalog)
    {
        if (profile.Kind is not (BackendKind.Claude or BackendKind.Codex))
        {
            return [];
        }

        var model = Selected(profile, catalog);
        return model?.ReasoningEfforts ?? catalog?.ReasoningEfforts ??
            (profile.Kind == BackendKind.Claude ? ClaudeLevels : CodexLevels);
    }

    internal static BackendProfile Normalize(BackendProfile profile, BackendModelCatalog? catalog)
    {
        if (profile.Kind == BackendKind.Claude && profile.Effort == "ultracode")
        {
            profile = profile with { Effort = "xhigh", Ultracode = true };
        }
        if (profile.Kind == BackendKind.Codex && profile.Effort == "persistent")
        {
            profile = profile with { Effort = null, Persistent = true };
        }
        var model = Selected(profile, catalog);
        var levels = Levels(profile, catalog);
        var effort = profile.Effort;
        if (catalog != null && effort != null && !levels.Contains(effort))
        {
            effort = effort == "xhigh" && levels.Contains("high") ? "high" : null;
        }
        var persistent = profile.Kind == BackendKind.Codex && profile.Persistent &&
            (catalog == null || model?.SupportsPersistent == true);
        var ultracode = profile.Kind == BackendKind.Claude && profile.Ultracode &&
            (catalog == null || model?.SupportsUltracode == true);
        return effort == profile.Effort && persistent == profile.Persistent && ultracode == profile.Ultracode
            ? profile : profile with { Effort = effort, Persistent = persistent, Ultracode = ultracode };
    }

    internal static string? CodexEffort(BackendProfile profile) => profile.Persistent ? "persistent" : profile.Effort;

    internal static string Label(string? value, BackendKind kind = BackendKind.None) => value switch
    {
        null or "" or "low" when kind == BackendKind.Codex => "Light",
        null or "" => "Low",
        "ultracode" => "Ultra Code",
        "xhigh" => "Extra High",
        _ => char.ToUpperInvariant(value[0]) + value[1..]
    };
}
