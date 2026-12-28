using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Workspace;

internal static class ToolAllowRuleMatcher
{
    private static readonly string[] CompoundMarkers = [";", "&", "|", "`", "$(", ">", "<", "\n"];
    private static readonly string[] PathKeys = ["file_path", "path", "notebook_path"];

    internal static bool CanAllow(ToolKind kind) => kind is not
        (ToolKind.Question or ToolKind.PlanExit or ToolKind.PlanEnter or ToolKind.Delegate or ToolKind.None);

    internal static bool Matches(IReadOnlyList<ToolAllowRule> rules, (string Name, string? Arguments) call, string root)
    {
        var kind = ToolClassifier.Classify(call.Name);
        if (UnityDiagnosticTools.NeedsApproval(call.Name) || !CanAllow(kind) || rules.Count == 0)
        {
            return false;
        }

        var input = ToolArguments.Parse(call.Arguments);
        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            if (rule.Tool == call.Name && Matches(rule, (kind, input), root))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsCompound(string command)
    {
        for (var index = 0; index < CompoundMarkers.Length; index++)
        {
            if (command.Contains(CompoundMarkers[index], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static string? ProjectPath(string? path, string root)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
        var relative = Path.GetRelativePath(Path.GetFullPath(root), full).Replace('\\', '/');
        return relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
    }

    private static bool Matches(ToolAllowRule rule, (ToolKind Kind, ToolArguments? Input) call, string root)
    {
        if (string.IsNullOrEmpty(rule.Pattern))
        {
            return call.Kind is not (ToolKind.Shell or ToolKind.Read or ToolKind.Write or ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Patch);
        }

        switch (call.Kind)
        {
            case ToolKind.Shell:
                var command = call.Input?.Text("command", "cmd")?.Trim();
                return command is not null && !IsCompound(command) &&
                    (command == rule.Pattern || command.StartsWith(rule.Pattern + " ", StringComparison.Ordinal));
            case ToolKind.Read or ToolKind.Write or ToolKind.Edit or ToolKind.MultiEdit:
                var relative = ProjectPath(call.Input?.Text(PathKeys), root);
                return relative is not null && InDirectory(relative, rule.Pattern);
            case ToolKind.WebFetch:
                return Uri.TryCreate(call.Input?.Text("url"), UriKind.Absolute, out var uri) &&
                    string.Equals(uri.Host, rule.Pattern, StringComparison.OrdinalIgnoreCase);
            default:
                return false;
        }
    }

    private static bool InDirectory(string relative, string directory) =>
        directory == "." || relative == directory || relative.StartsWith(directory.TrimEnd('/') + "/", StringComparison.Ordinal);
}
