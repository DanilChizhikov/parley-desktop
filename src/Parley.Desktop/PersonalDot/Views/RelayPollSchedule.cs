namespace Parley.Desktop.PersonalDot.Views;

internal readonly record struct RelayPollTarget(Guid ConversationId, Guid RequestId, Guid ConnectionRevision);
internal readonly record struct RelayPollDecision(RelayPollTarget? Target);

// UI-thread-only schedule. The caller admits at most one poll, after any foreground
// action. Time is monotonic and supplied explicitly so no wall clock changes affect it.
internal sealed class RelayPollSchedule
{
    internal static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan BackgroundInterval = TimeSpan.FromSeconds(15);
    private bool _enabled;
    private RelayPollTarget? _active;
    private TimeSpan _activeSince;
    private TimeSpan _nextActive;
    private TimeSpan _nextBackground;
    private bool _fresh;
    private int _failures;

    internal void Update(TimeSpan now, bool enabled, RelayPollTarget? active)
    {
        if (!enabled)
        {
            _enabled = false;
            _active = null;
            _fresh = false;
            return;
        }
        if (!_enabled)
        {
            _enabled = true;
            _nextBackground = now + BackgroundInterval;
        }
        if (_active == active) return;
        _active = active;
        _activeSince = _nextActive = now;
        _fresh = active.HasValue;
        _failures = 0;
    }

    internal RelayPollDecision? TryTake(TimeSpan now)
    {
        if (!_enabled) return null;
        // New selected request gets immediate attention, then the ordinary background
        // round robin retains a slot every 15 seconds even while it remains pending.
        if (now >= _nextBackground && (!_fresh || now >= _nextBackground + ActiveInterval))
        {
            _nextBackground = now + BackgroundInterval;
            return new RelayPollDecision(null);
        }
        if (_active is not { } target || now < _nextActive) return null;
        _fresh = false;
        _nextActive = now + ActiveInterval;
        return new RelayPollDecision(target);
    }

    // Rearm the dispatcher for the actual deadline rather than sampling at the polling
    // interval. Network completion time means a fixed interval would often skip a tick.
    internal TimeSpan DelayUntilNext(TimeSpan now)
    {
        if (!_enabled) return BackgroundInterval;
        var due = _active is not null && _nextActive < _nextBackground ? _nextActive : _nextBackground;
        var remaining = due - now;
        return remaining <= TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : remaining;
    }

    internal void Complete(TimeSpan now, RelayPollDecision poll, bool succeeded)
    {
        if (!_enabled || poll.Target is not { } target || target != _active) return;
        _failures = succeeded ? 0 : Math.Min(4, _failures + 1);
        var age = now - _activeSince;
        var interval = age < TimeSpan.FromSeconds(20) ? 1 : age < TimeSpan.FromMinutes(1) ? 2 : 5;
        if (_failures > 0) interval = Math.Max(interval, Math.Min(15, 1 << _failures));
        _nextActive = now + TimeSpan.FromSeconds(interval);
    }
}
