using Parley.Core;

namespace Parley.Desktop.Workspace;

internal sealed record SavedSession(Guid Id, BackendProfile Profile, DateTimeOffset CreatedAt)
{
    private const int MaxTitleLength = 60;

    public PermissionMode Mode { get; init; } = PermissionMode.Manual;
    public AutoMergeMode AutoMerge { get; init; }
    public string? Title { get; init; }

    internal static string TitleFromPrompt(string prompt)
    {
        var title = prompt.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (title.Length <= MaxTitleLength)
        {
            return title;
        }

        var length = MaxTitleLength - 1;
        if (char.IsHighSurrogate(title[length - 1]))
        {
            length--;
        }

        return title[..length] + "…";
    }
}
