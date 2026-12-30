using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

internal static class WorkspacePaths
{
    internal static LiveTestProfile? TestProfile { get; private set; }

    internal static void UseTestProfile(LiveTestProfile profile)
    {
        profile.RequireSame();
        TestProfile = profile;
    }

    internal static void RequireTestProfile() => TestProfile?.RequireSame();

    internal static string FallbackDirectory()
    {
        RequireTestProfile();
        return TestProfile?.DirectoryPath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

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
        if (TestProfile is { } profile)
        {
            profile.RequireSame();
            return profile.DirectoryPath;
        }
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "Parley", "Desktop");
    }
}
