using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed record ApprovedModeChange(Guid TurnId, PermissionMode Mode, SavedSession Expected)
{
    internal bool IsPlanReview { get; init; }
    internal bool Applied { get; init; }
    internal Guid SelectionRevision { get; } = Guid.NewGuid();

    internal bool MatchesRuntime(SavedSession session) =>
        session.Id == Expected.Id && session.ActiveRuntime == Expected.ActiveRuntime &&
        session.Profile == Expected.Profile;

    internal bool MatchesSelection(SavedSession session) =>
        MatchesRuntime(session) && session.SelectionRevision == Expected.SelectionRevision && session.NextProfile == Expected.NextProfile && session.NextMode == Expected.NextMode &&
        (Expected.NextProfile is not { } profile || profile.SameAccount(Expected.Profile));

    internal SavedSession Apply(SavedSession session, bool allowSelection = true)
    {
        if (!MatchesRuntime(session))
            return session;
        var actual = Applied ? session with { Mode = Mode } : session;
        return allowSelection && MatchesSelection(session) ? actual with { NextMode = Mode, SelectionRevision = SelectionRevision } : actual;
    }
}
