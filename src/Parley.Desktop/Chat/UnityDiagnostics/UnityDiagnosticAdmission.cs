using Parley.Core;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityDiagnosticAdmission(
    (SessionAccess Session, UnityDiagnosticAccess Access, UnityDiagnosticLifetime Lifetime) owner,
    (string Name, DiagnosticToolGrant? Grant, CancellationToken Caller, CancellationToken Operation) effect)
{
    internal bool IsCurrent => owner.Session.IsWritable && owner.Access.IsActive && owner.Lifetime.IsActive &&
        (!UnityDiagnosticTools.NeedsApproval(effect.Name) || effect.Grant?.Allows(effect.Name) == true);

    internal void ThrowIfCancelled(CancellationToken deadline)
    {
        effect.Caller.ThrowIfCancellationRequested();
        effect.Operation.ThrowIfCancellationRequested();
        deadline.ThrowIfCancellationRequested();
    }

    internal ValueTask<IDisposable> AcquireAsync(CancellationToken deadline) =>
        owner.Session.AcquireEffectAdmissionAsync(effect.Caller, deadline);
}
