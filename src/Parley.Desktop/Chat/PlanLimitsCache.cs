using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class PlanLimitsCache
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(2);

    private readonly List<(BackendProfile Profile, PlanLimitsReported Limits, DateTimeOffset UpdatedAt)> _entries = [];

    internal void Remember(BackendProfile profile, PlanLimitsReported? limits, DateTimeOffset now)
    {
        if (limits is null)
        {
            return;
        }

        var index = IndexOf(profile);
        var entry = (profile, limits, now);
        if (index >= 0)
        {
            _entries[index] = entry;
            return;
        }

        _entries.Add(entry);
    }

    internal PlanLimitsReported? Find(BackendProfile profile)
    {
        var index = IndexOf(profile);
        return index >= 0 ? _entries[index].Limits : null;
    }

    internal bool IsFresh(BackendProfile profile, DateTimeOffset now)
    {
        var index = IndexOf(profile);
        return index >= 0 && now - _entries[index].UpdatedAt < FreshFor;
    }

    private int IndexOf(BackendProfile profile)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            if (_entries[index].Profile.SameAccount(profile))
            {
                return index;
            }
        }

        return -1;
    }
}
