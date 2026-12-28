using Parley.Core;
using Parley.Desktop.Chat.UnityDiagnostics;

namespace Parley.Desktop.Chat;

internal sealed partial class ProjectChat
{
    internal UnityDiagnosticClient? UnityDiagnosticsClient { get; init; }

    private UnityDiagnosticAccess? _unityDiagnosticAccess;
    private bool _declinedUnityDiagnostics;

    internal async Task<UnityEditorTarget?> PrepareUnityDiagnosticsAsync(PermissionMode mode, CancellationToken token)
    {
        if (mode != PermissionMode.Plan || IsRunning || !CanCompose || !UnityDiagnosticsEligible(false) ||
            _declinedUnityDiagnostics || UnityDiagnosticsClient is not { } client)
        {
            return null;
        }

        if (_unityDiagnosticAccess is { IsActive: true } granted)
        {
            if (await client.IsCurrentAsync(granted.Target, token))
            {
                return null;
            }

            granted.Revoke();
        }

        return await client.DiscoverAsync(WorkingDirectory, token);
    }

    internal void SetUnityDiagnosticConsent(UnityEditorTarget target, bool allowed)
    {
        _unityDiagnosticAccess?.Revoke();
        _unityDiagnosticAccess = null;
        _declinedUnityDiagnostics = !allowed;
        if (allowed && !IsRunning && CanCompose && UnityDiagnosticsEligible(false) &&
            UnityDiagnosticPaths.ProjectRoot(WorkingDirectory) == target.Root)
        {
            _unityDiagnosticAccess = new UnityDiagnosticAccess(target);
        }
    }

    private UnityDiagnosticAccess? UnityDiagnosticsFor(bool lead) =>
        _unityDiagnosticAccess is { IsActive: true } access && UnityDiagnosticsEligible(lead) &&
        UnityDiagnosticPaths.ProjectRoot(WorkingDirectory) == access.Target.Root ? access : null;

    private bool UnityDiagnosticsEligible(bool lead) =>
        !lead && !Session.LeadWorker && !Session.LeadReadOnly && !Session.LeadWorktreeOwner.HasValue &&
        !LeadPinned && !_delegatedExecution && !_leadExecution && !_disposing && !HasWorktree &&
        Session.DraftWorktree != true && UnityDiagnosticPaths.ProjectRoot(Root) is { } root &&
        string.Equals(UnityDiagnosticPaths.ProjectRoot(WorkingDirectory), root, StringComparison.Ordinal);
}
