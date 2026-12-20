namespace Parley.Desktop.Chat.Launch;

internal static class ClaudeArgumentFilter
{
    private static readonly string[] ManagedWithValue =
    [
        "--output-format", "--input-format", "--permission-mode", "--permission-prompt-tool", "--mcp-config",
        "--settings", "--setting-sources", "--resume", "-r", "--model", "--effort", "--tools", "--allowedTools", "--allowed-tools",
        "--disallowedTools", "--disallowed-tools", "--session-id", "--fork-session",
    ];

    private static readonly string[] ManagedFlags =
    [
        "-p", "--print", "--strict-mcp-config", "--verbose", "--include-partial-messages", "--continue", "-c",
        "--dangerously-skip-permissions", "--replay-user-messages",
    ];

    internal static IReadOnlyList<string> Filter(IReadOnlyList<string> arguments)
    {
        var result = new List<string>();
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var name = argument.Split('=', 2)[0];
            if (ManagedFlags.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            if (ManagedWithValue.Contains(name, StringComparer.Ordinal))
            {
                if (!argument.Contains('=', StringComparison.Ordinal))
                {
                    index++;
                }

                continue;
            }

            result.Add(argument);
        }

        return result;
    }
}
