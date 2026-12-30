namespace Parley.Desktop.Configuration;

internal sealed class McpLibraryReadState
{
    private long _revision;
    private long _loadedRevision = -1;
    private Task? _flight;

    internal string? Value { get; private set; }
    internal bool IsLoading => _flight is not null;

    internal void Invalidate()
    {
        _revision++;
        Value = null;
    }

    internal void Set(string value)
    {
        _revision++;
        _loadedRevision = _revision;
        Value = value;
    }

    internal async Task LoadAsync(Func<Task<string>> read, Action publish, CancellationToken token)
    {
        while (!token.IsCancellationRequested && _loadedRevision != _revision)
        {
            await (_flight ??= ReadAsync(_revision, read, publish, token));
        }
    }

    private async Task ReadAsync(long revision, Func<Task<string>> read, Action publish, CancellationToken token)
    {
        await Task.Yield();
        string loaded;
        try
        {
            token.ThrowIfCancellationRequested();
            loaded = await read();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            _flight = null;
        }

        if (token.IsCancellationRequested || revision != _revision)
            return;

        Value = loaded;
        _loadedRevision = revision;
        publish();
    }
}
