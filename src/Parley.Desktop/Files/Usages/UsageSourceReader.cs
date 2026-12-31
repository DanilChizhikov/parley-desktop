using Parley.Desktop.Workspace;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageSourceReader
{
    private const int MaximumFiles = 3_500;
    private const int MaximumCharacters = 16 * 1024 * 1024;
    private const int MaximumEntries = 100_000;
    private const int MaximumDescriptors = 256;

    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "artifacts", "TestResults", "node_modules", "PackageCache",
    };

    private static readonly HashSet<string> UnityRootGenerated = new(StringComparer.OrdinalIgnoreCase)
    {
        "Library", "Temp", "Logs", "Build", "Builds", "UserSettings",
    };

    internal static bool IsCSharp(string path) => string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase);

    internal static bool IsUnityRoot(string root) => File.Exists(Path.Combine(root, "ProjectSettings", "ProjectVersion.txt"));

    internal static bool IsIgnored(string relative, bool unityRoot = false)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith('.') || Ignored.Contains(parts[i]) || unityRoot && i == 0 && UnityRootGenerated.Contains(parts[i]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsIgnored(ProjectFiles files, string relative)
    {
        if (files.Folders.Count == 0)
            return IsIgnored(relative, IsUnityRoot(files.Root));
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length < 2)
            return true;
        foreach (var folder in files.Folders)
        {
            if (WorkspacePaths.Equal(parts[0], folder.Alias))
                return IsIgnored(Path.Combine(parts[1..]), IsUnityRoot(folder.Path));
        }
        return true;
    }

    private static bool IsIgnoredInRoots(string relative, IReadOnlyList<(string Alias, bool Unity)> roots)
    {
        if (roots.Count == 1 && roots[0].Alias.Length == 0)
            return IsIgnored(relative, roots[0].Unity);
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length < 2)
            return true;
        for (var index = 0; index < roots.Count; index++)
        {
            if (WorkspacePaths.Equal(parts[0], roots[index].Alias))
                return IsIgnored(Path.Combine(parts[1..]), roots[index].Unity);
        }
        return true;
    }

    internal async Task<IReadOnlyList<UsageSource>> ReadAsync(ProjectFiles files, UsageSource? current, CancellationToken token)
    {
        var sources = new List<UsageSource>();
        var descriptors = new List<string>();
        var roots = files.Folders.Count == 0
            ? new[] { (Alias: string.Empty, Unity: IsUnityRoot(files.Root)) }
            : files.Folders.Select(folder => (folder.Alias, Unity: IsUnityRoot(folder.Path))).ToArray();
        var pending = new Stack<(string Relative, bool Unity, bool RootLevel)>();
        for (var index = 0; index < roots.Length; index++)
            pending.Push((roots[index].Alias, roots[index].Unity, true));
        var entries = 0;
        var characters = 0;
        while (pending.TryPop(out var entry))
        {
            var (relative, unityRoot, rootLevel) = entry;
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
                if (name.StartsWith('.') || Ignored.Contains(name) || unityRoot && rootLevel && UnityRootGenerated.Contains(name))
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
                    pending.Push((child, unityRoot, false));
                    continue;
                }

                var extension = Path.GetExtension(child);
                if (extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase) || extension.Equals(".asmref", StringComparison.OrdinalIgnoreCase))
                {
                    if (descriptors.Count >= MaximumDescriptors)
                    {
                        throw new InvalidOperationException("The workspace contains too many assembly definitions.");
                    }

                    descriptors.Add(child);
                    continue;
                }

                if (!IsCSharp(child))
                {
                    continue;
                }

                var preview = current is not null && WorkspacePaths.Equal(child, current.Path) ? null : await files.ReadAsync(child, token).ConfigureAwait(false);
                if (preview?.State == FilePreviewState.TooLarge)
                {
                    throw new InvalidOperationException("A C# source file exceeds the code usage analysis limit.");
                }

                var text = preview is null ? current?.Text : preview.State == FilePreviewState.Text ? preview.Text : null;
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

        if (current is not null && !sources.Any(source => WorkspacePaths.Equal(source.Path, current.Path)) && IsCSharp(current.Path) && !IsIgnoredInRoots(current.Path, roots))
        {
            files.Resolve(current.Path, directory: false);
            if (sources.Count >= MaximumFiles || current.Text.Length > MaximumCharacters - characters)
            {
                throw new InvalidOperationException("The workspace is too large for code usage analysis.");
            }

            sources.Add(current);
        }

        var map = new UsageAssemblyMap();
        return await map.AssignAsync(files, (sources, descriptors), token).ConfigureAwait(false);
    }
}
