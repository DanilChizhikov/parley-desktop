using Parley.Core;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Workspace;

internal sealed record ModelChoice(string? Model, string? Effort)
{
    internal static string Key(BackendProfile profile) => $"{profile.Kind}:{profile.Id:D}";

    internal static IReadOnlyList<string> Levels(BackendProfile profile, BackendModelCatalog? catalog)
    {
        if (profile.Kind is not (BackendKind.Claude or BackendKind.Codex))
        {
            return [];
        }

        var model = catalog?.Models.FirstOrDefault(item => item.Id == profile.Model);
        if (model?.ReasoningEfforts is { } levels)
        {
            return levels;
        }

        return catalog?.ReasoningEfforts ?? (profile.Kind == BackendKind.Claude
            ? ["low", "medium", "high", "xhigh", "max", "ultracode"] : ["low", "medium", "high"]);
    }

    internal static BackendProfile Normalize(BackendProfile profile, BackendModelCatalog? catalog)
    {
        if (profile.Effort == null || catalog == null)
        {
            return profile;
        }
        var levels = Levels(profile, catalog);
        return levels.Contains(profile.Effort) ? profile : profile with { Effort = null };
    }

    internal static string Label(string? value) => value switch
    {
        null or "" => UiText.Get("ModelDefault"),
        "ultracode" => "Ultra Code",
        "xhigh" => "XHigh",
        _ => char.ToUpperInvariant(value[0]) + value[1..]
    };
}
