using System.Globalization;
using Parley.Desktop.Properties;

namespace Parley.Desktop.Chat.Presentation;

internal static class ToolText
{
    internal const int MaxOutput = 6000;
    internal const int MaxSummary = 120;
    internal const int MaxFallbackSummary = 80;

    internal static string Truncate(string? text, int max)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max)
        {
            return text ?? string.Empty;
        }

        var cut = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        var more = (text.Length - cut).ToString("N0", CultureInfo.CurrentCulture);
        return text[..cut] + "\n" + UiText.Format("ToolMoreCharacters", more);
    }

    internal static string Output(string? result, bool finished)
    {
        if (result is null)
        {
            return finished ? UiText.Get("ToolNoOutput") : UiText.Get("ToolRunning");
        }

        return result.Length == 0 ? UiText.Get("ToolNoOutput") : Truncate(result, MaxOutput);
    }

    internal static string Line(string? text, int max)
    {
        var single = (text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return single.Length <= max ? single : single[..max].TrimEnd() + "…";
    }

    internal static string Relative(string? path, string? root)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(path))
        {
            return path;
        }

        var relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative.Replace('\\', '/');
    }

    internal static string Language(string? path)
    {
        var extension = string.IsNullOrEmpty(path) ? string.Empty : Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".cs" => "csharp",
            ".json" => "json",
            ".sh" or ".zsh" or ".bash" => "bash",
            ".js" or ".mjs" or ".cjs" => "javascript",
            ".ts" or ".tsx" => "typescript",
            ".py" => "python",
            ".md" => "markdown",
            ".css" => "css",
            ".xml" or ".axaml" or ".xaml" or ".csproj" => "xml",
            ".yaml" or ".yml" => "yaml",
            ".html" => "html",
            ".rs" => "rust",
            ".go" => "go",
            _ => "text",
        };
    }
}
