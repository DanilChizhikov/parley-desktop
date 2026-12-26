namespace Parley.Desktop.Chat.Lead;

internal static class LeadLanguage
{
    internal static string? Read(string root)
    {
        var path = Path.Combine(root, "project-context.md");
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 256 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }
            foreach (var line in File.ReadLines(path))
            {
                var clean = line.Trim().TrimStart('-', '*', ' ').Replace("**", string.Empty);
                const string prefix = "Output language:";
                if (clean.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var value = clean[prefix.Length..].Trim();
                    return value.Length is > 0 and <= 40 && value.All(character => char.IsLetter(character) ||
                        character is ' ' or '-' or '(' or ')') ? value : null;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    internal static string Apply(string prompt, string? language) => language is null ? prompt
        : "Use this project output language for all brief and report content: " + language + ".\n" + prompt;
}
