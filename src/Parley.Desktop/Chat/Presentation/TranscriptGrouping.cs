using Parley.Core;

namespace Parley.Desktop.Chat.Presentation;

internal static class TranscriptGrouping
{
    internal static bool CanGroup(ChatLine line) =>
        line.Tool is { Status: ToolRunStatus.Done, Children.Count: 0 } tool &&
        line.Decision is not (ApprovalOutcome.Denied or ApprovalOutcome.Cancelled) &&
        ToolClassifier.Classify(tool.Name) is ToolKind.Read or ToolKind.Search;

    internal static int End(IReadOnlyList<ChatLine> lines, int start, int limit)
    {
        var turn = lines[start].TurnId;
        var end = start + 1;
        while (end < limit && lines[end].TurnId == turn && CanGroup(lines[end]))
        {
            end++;
        }
        return end;
    }
}
