using Parley.Core;

namespace Parley.Desktop.Chat;

internal static class CliLocator
{
    internal static string Find(string? configuredPath, string command)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (Path.IsPathFullyQualified(configuredPath) && File.Exists(configuredPath))
            {
                return configuredPath;
            }

            throw Missing(command);
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var directories = path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathFullyQualified).ToList();
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            directories.Add(Path.Combine(local, "Programs", command));
        }
        else
        {
            directories.AddRange(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", Path.Combine(home, ".local", "bin")]);
        }

        var names = OperatingSystem.IsWindows() ? new[] { command + ".exe", command } : [command];
        for (var index = 0; index < directories.Count; index++)
        {
            var directory = directories[index];
            for (var nameIndex = 0; nameIndex < names.Length; nameIndex++)
            {
                var candidate = Path.Combine(directory, names[nameIndex]);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw Missing(command);
    }

    private static AgentBackendException Missing(string command) =>
        new($"{command}_cli_not_found", $"The {command} CLI is unavailable.");
}
