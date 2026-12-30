namespace Parley.Desktop.Chat.Presentation;

internal static class ToolClassifier
{
    private const string McpPrefix = "mcp__";

    internal static ToolKind Classify(string? name) => name switch
    {
        null or "" => ToolKind.Other,
        "Bash" or "PowerShell" or "shell" or "exec_command" or "command_execution" or "local_shell" or "run_command" => ToolKind.Shell,
        "Read" or "read_file" or "view" or "view_file" or "NotebookRead" => ToolKind.Read,
        "Write" or "write_file" or "create_file" => ToolKind.Write,
        "Edit" or "edit" or "edit_file" or "str_replace" or "NotebookEdit" => ToolKind.Edit,
        "MultiEdit" => ToolKind.MultiEdit,
        "Glob" or "Grep" or "search" or "grep" or "glob" or "list_files" or "find_files" or "LS" => ToolKind.Search,
        "WebFetch" or "fetch" or "web_fetch" => ToolKind.WebFetch,
        "WebSearch" or "web_search" => ToolKind.WebSearch,
        "Agent" or "Task" => ToolKind.Agent,
        "TodoWrite" or "update_plan" or "update_chat_plan" => ToolKind.Todo,
        "AskUserQuestion" => ToolKind.Question,
        "ExitPlanMode" => ToolKind.PlanExit,
        "EnterPlanMode" => ToolKind.PlanEnter,
        "Skill" => ToolKind.Skill,
        "ApplyPatch" or "apply_patch" or "file_change" => ToolKind.Patch,
        "ViewImage" or "view_image" => ToolKind.Image,
        "delegate_task" => ToolKind.Delegate,
        _ when name.StartsWith(McpPrefix, StringComparison.Ordinal) => ToolKind.Mcp,
        _ => ToolKind.Other,
    };

    internal static string DisplayName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "Tool";
        }

        if (!name.StartsWith(McpPrefix, StringComparison.Ordinal))
        {
            return name;
        }

        var remainder = name[McpPrefix.Length..];
        var separator = remainder.IndexOf("__", StringComparison.Ordinal);
        return separator <= 0 ? name : remainder[..separator] + " · " + remainder[(separator + 2)..];
    }

    internal static bool ExpandedByDefault(ToolKind kind, bool failed) => failed || kind is
        ToolKind.Edit or ToolKind.MultiEdit or ToolKind.Write or ToolKind.Agent or ToolKind.PlanExit or
        ToolKind.Question or ToolKind.Patch or ToolKind.Delegate;
}
