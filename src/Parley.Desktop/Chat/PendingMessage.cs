namespace Parley.Desktop.Chat;

internal sealed class PendingMessage(ChatSubmission submission, WorktreeAutoMerge? merge)
{
    internal ChatSubmission Submission { get; } = submission;
    internal WorktreeAutoMerge? Merge { get; } = merge;
    internal bool Failed { get; set; }
    internal bool Unconfirmed { get; set; }
    internal bool Sending { get; set; }
    internal bool CanRestoreDraft { get; set; } = true;
}
