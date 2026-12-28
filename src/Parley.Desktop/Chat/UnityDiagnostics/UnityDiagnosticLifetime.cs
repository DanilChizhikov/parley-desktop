namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityDiagnosticLifetime
{
    internal bool IsActive => !_retired;

    private volatile bool _retired;

    internal void Retire() => _retired = true;
}
