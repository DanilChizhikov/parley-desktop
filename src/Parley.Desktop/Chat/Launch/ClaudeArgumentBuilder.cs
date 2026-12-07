using Parley.Desktop.Configuration;

namespace Parley.Desktop.Chat.Launch;

internal static class ClaudeArgumentBuilder
{
    internal static IReadOnlyList<string> Build(string? extraArguments, IReadOnlyList<string> directories)
    {
        var arguments = new List<string>();
        var split = CommandLineSplitter.Split(extraArguments);
        var custom = ClaudeArgumentFilter.Filter(split);
        arguments.AddRange(custom);
        for (var index = 0; index < directories.Count; index++)
        {
            var directory = directories[index];
            if (!string.IsNullOrWhiteSpace(directory))
            {
                arguments.Add("--add-dir");
                arguments.Add(directory);
            }
        }

        return arguments;
    }
}
