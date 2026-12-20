namespace Parley.Desktop.Chat;

internal sealed class MessageOutbox
{
    internal List<PendingMessage> Items { get; } = [];
    internal int Queued => Items.Count(IsQueued);

    internal PendingMessage? TakeNext()
    {
        var index = Items.FindIndex(IsQueued);
        if (index < 0)
        {
            return null;
        }

        var next = Items[index];
        Items.RemoveAt(index);
        return next;
    }

    internal void ClearQueue() => Items.RemoveAll(IsQueued);

    internal IEnumerable<ChatSubmission> Undelivered() => Items.Where(item => item is
        { CanRestoreDraft: true, Unconfirmed: false, Sending: false }).Select(item => item.Submission);

    private static bool IsQueued(PendingMessage entry) => !entry.Failed && !entry.Unconfirmed && !entry.Sending;
}
