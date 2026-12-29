namespace Parley.Desktop.PersonalDot.Views;

internal sealed class DotBoundContextFile : IDisposable
{
    private readonly string _path;
    private readonly FileStream _stream;
    private readonly DotContextFileStamp _stamp;

    internal DotBoundContextFile(string path)
    {
        _path = path;
        _stream = DotSafeFileOpen.Open(path);
        try
        {
            _stamp = DotContextFileStamp.Read(_stream.SafeFileHandle);
            RequireCurrent();
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    internal async Task<byte[]> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RequireCurrent();
        if (_stamp.Size is < 0 or > DotContextFiles.MaximumFileBytes)
            throw new IOException("The selected file exceeds the allowed size.");
        _stream.Position = 0;
        var bytes = new byte[checked((int)_stamp.Size)];
        await _stream.ReadExactlyAsync(bytes, token);
        var extra = new byte[1];
        if (await _stream.ReadAsync(extra, token) != 0)
            throw new IOException("The selected file changed while being read.");
        RequireCurrent();
        token.ThrowIfCancellationRequested();
        return bytes;
    }

    private void RequireCurrent()
    {
        if (DotContextFileStamp.Read(_stream.SafeFileHandle) != _stamp)
            throw new IOException("The selected file changed.");
        using var current = DotSafeFileOpen.Open(_path);
        if (DotContextFileStamp.Read(current.SafeFileHandle) != _stamp)
            throw new IOException("The selected path no longer names the original file.");
    }

    public void Dispose() => _stream.Dispose();
}
