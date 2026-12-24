using Avalonia.Threading;

namespace Parley.Desktop.Files.Usages;

internal sealed class UsageIndexSession(UsageSourceReader reader, CodeUsageAnalysis analysis) : IDisposable
{
    private static readonly SemaphoreSlim BuildSlots = new(1);

    private ProjectFiles? _files;
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _request;
    private UsageSource? _current;
    private CancellationToken _rootToken;
    private bool _disposed;
    private bool _unityRoot;
    private int _pendingInvalidation;

    internal UsageIndex? Index { get; private set; }
    internal UsageIndexState State { get; private set; }

    internal event Action? Changed;

    public void Dispose()
    {
        _disposed = true;
        SetRoot(null, default);
    }

    internal void SetRoot(ProjectFiles? files, CancellationToken token)
    {
        _watcher?.Dispose();
        _watcher = null;
        CancelRequest();
        _files = files;
        _unityRoot = files is not null && UsageSourceReader.IsUnityRoot(files);
        _rootToken = token;
        _current = null;
        Index = null;
        State = UsageIndexState.None;
        Changed?.Invoke();
    }

    internal void Update(UsageSource current, bool force = false)
    {
        if (_disposed || _files is not { } files)
        {
            return;
        }

        if (!force && Index?.Document(current.Path) is { } indexed && string.Equals(current.Text, indexed.Text, StringComparison.Ordinal))
        {
            _current = current;
            return;
        }

        if (!force && _request is not null && _current == current)
        {
            return;
        }

        _current = current;
        EnsureWatcher(files);
        Start(files, current);
    }

    internal void ClearCurrent(bool invalidate = false)
    {
        _current = null;
        CancelRequest();
        if (invalidate)
        {
            Index = null;
        }

        if (Index is null)
        {
            State = UsageIndexState.None;
            Changed?.Invoke();
        }
    }

    internal void Refresh()
    {
        if (!_disposed && _files is { } files)
        {
            EnsureWatcher(files);
            Start(files, _current);
        }
    }

    private void Start(ProjectFiles files, UsageSource? source)
    {
        CancelRequest();
        Index = null;
        State = UsageIndexState.Indexing;
        var request = CancellationTokenSource.CreateLinkedTokenSource(_rootToken);
        _request = request;
        Changed?.Invoke();
        _ = BuildAsync(files, source, request);
    }

    private async Task BuildAsync(ProjectFiles files, UsageSource? source, CancellationTokenSource request)
    {
        using (request)
        {
            var token = request.Token;
            try
            {
                await Task.Delay(300, token);
                await BuildSlots.WaitAsync(token);
                UsageIndex index;
                try
                {
                    index = await Task.Run(async () =>
                    {
                        var sources = await reader.ReadAsync(files, source, token).ConfigureAwait(false);
                        return analysis.Build(sources, token);
                    }, token);
                }
                finally
                {
                    BuildSlots.Release();
                }
                token.ThrowIfCancellationRequested();
                if (ReferenceEquals(_request, request))
                {
                    Index = index;
                    State = UsageIndexState.Ready;
                    Changed?.Invoke();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested && ReferenceEquals(_request, request))
                {
                    Index = null;
                    State = UsageIndexState.Unavailable;
                    Changed?.Invoke();
                }
            }
            finally
            {
                if (ReferenceEquals(_request, request))
                {
                    _request = null;
                }
            }
        }
    }

    private void CancelRequest()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
    }

    private void EnsureWatcher(ProjectFiles files)
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(files.Root);
            _watcher = watcher;
            watcher.IncludeSubdirectories = true;
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName;
            watcher.Filters.Add("*.cs");
            watcher.Filters.Add("*.csproj");
            watcher.Filters.Add("*.asmdef");
            watcher.Filters.Add("*.asmref");
            watcher.Filters.Add("*.asmdef.meta");
            FileSystemEventHandler changed = (_, args) => OnChanged(files, args.FullPath);
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Deleted += changed;
            watcher.Renamed += (_, args) =>
            {
                OnChanged(files, args.OldFullPath);
                OnChanged(files, args.FullPath);
            };
            watcher.Error += (_, _) => OnChanged(files, null);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void OnChanged(ProjectFiles files, string? path)
    {
        if (path is not null)
        {
            var relative = Path.GetRelativePath(files.Root, path);
            if (UsageSourceReader.IsIgnored(relative, _unityRoot))
            {
                return;
            }
        }

        if (Interlocked.Exchange(ref _pendingInvalidation, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _pendingInvalidation, 0);
            if (_disposed || !ReferenceEquals(files, _files))
            {
                return;
            }

            if (_current is { } source)
            {
                Start(files, source);
            }
            else
            {
                Index = null;
                State = UsageIndexState.None;
                Changed?.Invoke();
            }
        });
    }
}
