using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

internal sealed record ProjectFolder(string Alias, string Path)
{
    internal static ProjectFolder[] Add(IReadOnlyList<ProjectFolder> folders, string path)
    {
        var normalized = WorkspacePaths.Normalize(path);
        var root = RegularPath.Check(normalized, true);
        var name = System.IO.Path.GetFileName(root);
        if (string.IsNullOrEmpty(name) || name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
            name.Equals(".parley", StringComparison.OrdinalIgnoreCase) || folders.Any(item => WorkspacePaths.Equal(item.Path, root)))
            throw new IOException("Choose a different project folder.");

        var stem = string.Concat(name.Select(ch => char.IsWhiteSpace(ch) || char.IsControl(ch) ? '-' : ch));
        var alias = stem;
        for (var suffix = 2; folders.Any(item => WorkspacePaths.Equal(item.Alias, alias)); suffix++)
            alias = $"{stem}-{suffix}";
        return [.. folders, new ProjectFolder(alias, root)];
    }
}
