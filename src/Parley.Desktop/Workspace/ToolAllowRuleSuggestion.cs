using Parley.Desktop.Chat.Presentation;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Workspace;

internal static class ToolAllowRuleSuggestion
{
    internal static ToolAllowRule? Suggest((string Name, string? Arguments) call, string root)
    {
        var kind = ToolClassifier.Classify(call.Name);
        if (UnityDiagnosticTools.NeedsApproval(call.Name) || !ToolAllowRuleMatcher.CanAllow(kind))
        {
            return null;
        }

        var input = ToolArguments.Parse(call.Arguments);
        switch (kind)
        {
            case ToolKind.Shell:
                var command = input?.Text("command", "cmd")?.Trim();
                if (string.IsNullOrEmpty(command) || ToolAllowRuleMatcher.IsCompound(command))
                {
                    return null;
                }

                var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var prefix = words.Length > 1 && IsSubcommand(words[1]) ? words[0] + " " + words[1] : words[0];
                return new ToolAllowRule(call.Name, prefix);
            case ToolKind.Read or ToolKind.Write or ToolKind.Edit or ToolKind.MultiEdit:
                var relative = ToolAllowRuleMatcher.ProjectPath(input?.Text("file_path", "path", "notebook_path"), root);
                if (relative is null)
                {
                    return null;
                }

                var directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                return new ToolAllowRule(call.Name, string.IsNullOrEmpty(directory) ? "." : directory);
            case ToolKind.WebFetch:
                return Uri.TryCreate(input?.Text("url"), UriKind.Absolute, out var uri) ? new ToolAllowRule(call.Name, uri.Host) : null;
            case ToolKind.Patch:
                return null;
            default:
                return new ToolAllowRule(call.Name, null);
        }
    }

    private static bool IsSubcommand(string word) =>
        word.Length > 0 && char.IsLetter(word[0]) && !word.Contains('/', StringComparison.Ordinal) &&
        !word.Contains('.', StringComparison.Ordinal) && !word.Contains('=', StringComparison.Ordinal);
}
