namespace Parley.Desktop.Chat;

internal sealed record ChatFileLink(string Path, int Line)
{
    internal static ChatFileLink? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_048 || text.Any(char.IsControl))
        {
            return null;
        }

        var path = Uri.UnescapeDataString(text.Trim());
        var line = 0;
        var anchor = path.LastIndexOf("#L", StringComparison.Ordinal);
        if (anchor < 0)
        {
            anchor = path.LastIndexOf(':');
        }

        if (anchor > 1)
        {
            var start = path[anchor] == '#' ? anchor + 2 : anchor + 1;
            var suffix = path.AsSpan(start);
            var end = suffix.IndexOf('-');
            if (int.TryParse(end < 0 ? suffix : suffix[..end], out var value) && value > 0)
            {
                line = value;
                path = path[..anchor];
            }
        }

        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !System.IO.Path.IsPathFullyQualified(path))
        {
            if (!uri.IsFile || uri.IsUnc)
            {
                return null;
            }

            path = uri.LocalPath;
        }

        if (path.StartsWith('#') || path.IndexOf('\0') >= 0)
        {
            return null;
        }

        return new ChatFileLink(path, line);
    }
}
