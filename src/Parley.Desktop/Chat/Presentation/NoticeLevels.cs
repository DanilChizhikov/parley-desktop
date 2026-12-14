namespace Parley.Desktop.Chat.Presentation;

internal static class NoticeLevels
{
    private static readonly string[] WarningMarkers =
        ["warning", "deprecation", "retry", "rerouted", "compacted", "limit", "interrupted", "denied", "unavailable"];

    private static readonly string[] ErrorMarkers = ["failed", "error", "invalid", "exited", "timeout"];

    internal static NoticeLevel Classify(string label, string? code)
    {
        if (label == "SpeakerError")
        {
            return NoticeLevel.Error;
        }

        if (string.IsNullOrEmpty(code))
        {
            return NoticeLevel.Info;
        }

        if (Contains(code, ErrorMarkers))
        {
            return NoticeLevel.Error;
        }

        return Contains(code, WarningMarkers) ? NoticeLevel.Warning : NoticeLevel.Info;
    }

    private static bool Contains(string code, string[] markers)
    {
        for (var index = 0; index < markers.Length; index++)
        {
            if (code.Contains(markers[index], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
