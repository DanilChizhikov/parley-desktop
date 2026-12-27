using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Lead;

internal sealed class LeadExecutionLease((string Root, string Directory) scope, Func<CancellationToken, Task<IDisposable>> acquire)
{
    private (string Root, string Directory) Scope { get; } = scope;
    private readonly object _sync = new();
    private Task<IDisposable>? _pending;
    private int _users;

    internal async Task<IDisposable> EnterAsync(CancellationToken token)
    {
        Task<IDisposable> pending;
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            _pending ??= acquire(token);
            pending = _pending;
            _users++;
        }

        try
        {
            await pending;
            token.ThrowIfCancellationRequested();
            return new Reservation(this);
        }
        catch
        {
            Release();
            throw;
        }
    }

    private void Release()
    {
        IDisposable? handle = null;
        lock (_sync)
        {
            _users--;
            if (_users == 0)
            {
                if (_pending?.IsCompletedSuccessfully == true)
                {
                    handle = _pending.Result;
                }
                _pending = null;
            }
        }
        handle?.Dispose();
    }

    internal sealed class Reservation(LeadExecutionLease owner) : IDisposable
    {
        private LeadExecutionLease? _owner = owner;

        internal bool Matches(string root, string directory) => _owner is { } active &&
            WorkspacePaths.Equal(active.Scope.Root, root) && WorkspacePaths.Equal(active.Scope.Directory, directory);

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }
}
