using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageSourceReader
{
    private const int MaximumFiles = 3_500;
    private const int MaximumCharacters = 16 * 1024 * 1024;
    private const int MaximumEntries = 100_000;

    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "Library", "Temp", "Logs", "Build", "Builds", "artifacts", "TestResults",
        "node_modules", "PackageCache", "UserSettings",
    };

    internal static bool IsCSharp(string path) => string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase);

    internal static bool IsIgnored(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith('.') || Ignored.Contains(parts[i]))
            {
                return true;
            }
        }

        return false;
    }

    internal async Task<IReadOnlyList<UsageSource>> ReadAsync(ProjectFiles files, UsageSource current, CancellationToken token)
    {
        var sources = new List<UsageSource>();
        var pending = new Stack<string>();
        pending.Push(string.Empty);
        var entries = 0;
        var characters = 0;
        while (pending.TryPop(out var relative))
        {
            token.ThrowIfCancellationRequested();
            var directory = files.Resolve(relative, directory: true);
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
                if (++entries > MaximumEntries)
                {
                    throw new InvalidOperationException("The workspace is too large for code usage analysis.");
                }

                var name = Path.GetFileName(path);
                if (name.StartsWith('.') || Ignored.Contains(name))
                {
                    continue;
                }

                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                var child = Path.Combine(relative, name);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    pending.Push(child);
                    continue;
                }

                if (!IsCSharp(child))
                {
                    continue;
                }

                var preview = WorkspacePaths.Equal(child, current.Path) ? null : await files.ReadAsync(child, token).ConfigureAwait(false);
                if (preview?.State == FilePreviewState.TooLarge)
                {
                    throw new InvalidOperationException("A C# source file exceeds the code usage analysis limit.");
                }

                var text = preview is null ? current.Text : preview.State == FilePreviewState.Text ? preview.Text : null;
                if (text is null)
                {
                    continue;
                }

                characters += text.Length;
                if (characters > MaximumCharacters || sources.Count >= MaximumFiles)
                {
                    throw new InvalidOperationException("The workspace is too large for code usage analysis.");
                }

                sources.Add(new UsageSource(child, text));
            }
        }

        if (!sources.Any(source => WorkspacePaths.Equal(source.Path, current.Path)) && IsCSharp(current.Path) && !IsIgnored(current.Path))
        {
            files.Resolve(current.Path, directory: false);
            if (sources.Count >= MaximumFiles || current.Text.Length > MaximumCharacters - characters)
            {
                throw new InvalidOperationException("The workspace is too large for code usage analysis.");
            }

            sources.Add(current);
        }

        return sources;
    }
}
