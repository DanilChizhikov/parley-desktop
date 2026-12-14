using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

internal static class WorkspacePaths
{
    internal static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static bool Equal(string? left, string? right) => Comparer.Equals(left, right);

    internal static string Normalize(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var normalizedPath = DesktopFileSystem.Instance.NormalizeSystemAliases(fullPath);
        return Path.TrimEndingDirectorySeparator(normalizedPath);
    }

    internal static string SettingsDirectory()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "Parley", "Desktop");
    }
}
