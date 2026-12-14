using System.Text;

namespace Parley.Desktop.Configuration;

internal static class ProjectSharedContext
{
    private const int MaximumFile = 64 * 1024;
    private static readonly string[] StandardFiles = ["AGENTS.md", "CLAUDE.md"];

    internal static IReadOnlyList<string> Directories(string root, ProjectSharedSettings settings)
    {
        var result = new List<string>();
        for (var index = 0; index < settings.ExtraDirectories.Count; index++)
        {
            var value = settings.ExtraDirectories[index].Trim();
            if (value.Length == 0)
            {
                continue;
            }

            var full = Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(root, value));
            if (Directory.Exists(full))
            {
                result.Add(full);
            }
        }

        return result;
    }

    internal static string? Instructions(string root, ProjectSharedSettings settings)
    {
        var builder = new StringBuilder();
        var files = new List<string>();
        if (settings.UseInstructionFiles)
        {
            files.AddRange(StandardFiles);
        }

        files.AddRange(settings.InstructionFiles);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < files.Count; index++)
        {
            var value = files[index].Trim();
            if (value.Length == 0)
            {
                continue;
            }

            var full = Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(root, value));
            if (!seen.Add(full) || !File.Exists(full))
            {
                continue;
            }

            var text = Read(full);
            if (!string.IsNullOrWhiteSpace(text))
            {
                builder.Append("From ").Append(Path.GetRelativePath(root, full).Replace('\\', '/')).Append(":\n").Append(text.Trim()).Append("\n\n");
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.Instructions))
        {
            builder.Append(settings.Instructions.Trim());
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    private static string? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[Math.Min(stream.Length, MaximumFile)];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
