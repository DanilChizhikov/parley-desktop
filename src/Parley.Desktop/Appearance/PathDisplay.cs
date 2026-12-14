namespace Parley.Desktop.Appearance;

internal static class PathDisplay
{
    internal static string Shorten(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0 && path.StartsWith(home, StringComparison.Ordinal) &&
            (path.Length == home.Length || path[home.Length] is '/' or '\\'))
        {
            return "~" + path[home.Length..];
        }

        return path;
    }
}
