namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotPreviewTransport : IDotMailTransport
{
    public Task<DotConnectionResult> TestAsync(DotConnectionSettings settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new DotConnectionResult(false, "Preview has no network access."));
    }

    public Task<DotSendResult> SendAsync(DotOutgoingMail mail, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new DotSendResult(DotDeliveryStatus.Rejected, "Preview has no network access."));
    }

    public Task<DotPollResult> PollAsync(DotPollRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new DotPollResult());
    }

    public Task<DotSendResult> ReconcileAsync(DotReconcileRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new DotSendResult(DotDeliveryStatus.Uncertain));
    }
}
