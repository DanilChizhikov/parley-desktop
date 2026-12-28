namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityDiagnosticAccess(UnityEditorTarget target)
{
    internal UnityEditorTarget Target { get; } = target;
    internal bool IsActive => !_revoked;

    private volatile bool _revoked;

    internal void Revoke() => _revoked = true;
}
