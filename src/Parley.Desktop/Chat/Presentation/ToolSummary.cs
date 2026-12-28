using System.Globalization;
using Parley.Desktop.Properties;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Chat.Presentation;

internal static class ToolSummary
{
    private static readonly string[] PathKeys = ["file_path", "path", "notebook_path", "filename", "file"];

    internal static string Describe(string? name, string? arguments, string? root)
    {
        if (name is UnityDiagnosticTools.Play or UnityDiagnosticTools.Stop)
        {
            return UiText.Get(name == UnityDiagnosticTools.Play ? "UnityPlayApproval" : "UnityStopApproval");
        }

        if (ToolArguments.Parse(arguments) is not { } input)
        {
            return string.Empty;
        }

        var kind = ToolClassifier.Classify(name);
        var summary = kind switch
        {
            ToolKind.Shell => input.Text("description") ?? input.Text("command", "cmd"),
            ToolKind.Read or ToolKind.Write or ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Image =>
                ToolText.Relative(input.Text(PathKeys), root),
            ToolKind.Search => Search(input, root),
            ToolKind.WebFetch => input.Text("url"),
            ToolKind.WebSearch => input.Text("query"),
            ToolKind.Agent => input.Text("description", "subagent_type"),
            ToolKind.Todo => Count(input.Count("todos") + input.Count("plan"), "ToolItems"),
            ToolKind.Question => Count(input.Count("questions"), "ToolQuestions"),
            ToolKind.PlanExit => UiText.Get("ToolPlanReady"),
            ToolKind.PlanEnter => UiText.Get("ToolPlanEnter"),
            ToolKind.Skill => input.Text("skill", "command", "name"),
            ToolKind.Patch => Changes(input, root),
            ToolKind.Delegate => Delegate(input),
            _ => ToolText.Line(input.FirstText(), ToolText.MaxFallbackSummary),
        };
        return ToolText.Line(summary, ToolText.MaxSummary);
    }

    private static string? Search(ToolArguments input, string? root)
    {
        var pattern = input.Text("pattern", "query", "glob");
        var path = ToolText.Relative(input.Text("path", "directory"), root);
        if (string.IsNullOrEmpty(pattern))
        {
            return path;
        }

        var format = UiText.Get("ToolSearchIn");
        return string.IsNullOrEmpty(path) ? pattern : string.Format(CultureInfo.CurrentCulture, format, pattern, path);
    }

    private static string? Count(int count, string resource) =>
        count == 0 ? null : string.Format(CultureInfo.CurrentCulture, UiText.Get(resource), count);

    private static string? Changes(ToolArguments input, string? root)
    {
        var changes = input.Items("changes");
        if (changes.Count == 0)
        {
            return ToolText.Relative(input.Text(PathKeys), root);
        }

        var first = ToolText.Relative(changes[0].Text(PathKeys), root);
        return changes.Count == 1 ? first : first + " " + UiText.Format("ToolMoreFiles", changes.Count - 1);
    }

    private static string? Delegate(ToolArguments input)
    {
        var role = input.Text("role");
        var prompt = input.Text("prompt", "task");
        return string.IsNullOrEmpty(role) ? prompt : $"{role} · {prompt}";
    }
}
