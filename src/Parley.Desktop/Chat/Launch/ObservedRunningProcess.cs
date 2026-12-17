using Parley.Core;

namespace Parley.Desktop.Chat.Launch;

internal sealed class ObservedRunningProcess(IRunningProcess inner, Stream output, Stream? input = null, IDisposable? owned = null)
    : IRunningProcess
{
    public Stream StandardInput => input ?? inner.StandardInput;
    public Stream StandardOutput => output;
    public Stream StandardError => inner.StandardError;

    public ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken) => inner.WaitForExitAsync(cancellationToken);

    public ValueTask TerminateAsync(CancellationToken cancellationToken) => inner.TerminateAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        try
        {
            await inner.DisposeAsync();
        }
        finally
        {
            owned?.Dispose();
        }
    }
}
