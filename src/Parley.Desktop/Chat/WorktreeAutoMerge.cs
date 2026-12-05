using Parley.Core;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Chat;

internal sealed class WorktreeAutoMerge(WorktreeMerge merge, Func<WorktreeReview, CancellationToken, Task> apply)
{
    internal async Task<WorktreeReview?> CaptureAsync(string project, (Guid Id, string Cwd) session, CancellationToken token)
    {
        try
        {
            return await merge.CaptureAsync(project, session, token);
        }
        catch (Exception error) when (CanLeaveForManualMerge(error))
        {
            return null;
        }
    }

    internal async Task CompleteAsync(string project,
        ((Guid Id, string Cwd) Session, WorktreeReview? Before, TurnStatus Status) turn, CancellationToken token)
    {
        if (turn.Status != TurnStatus.Completed || turn.Before is not { Target: { } branch } before ||
            token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var after = await merge.CaptureAsync(project, turn.Session, token);
            if (after.Target == branch && (after.Tree != before.Tree || after.SessionHead != before.SessionHead))
            {
                await apply(after, token);
            }
        }
        catch (Exception error) when (CanLeaveForManualMerge(error))
        {
        }
    }

    private static bool CanLeaveForManualMerge(Exception error) =>
        error is AgentBackendException or IOException or UnauthorizedAccessException or OperationCanceledException or SessionOwnershipException;
}
