using Parley.Core;

namespace Parley.Desktop.Chat.Launch;

internal sealed class ObservedRunningProcess(IRunningProcess inner, Stream output) : IRunningProcess
{
    public Stream StandardInput => inner.StandardInput;
    public Stream StandardOutput => output;
    public Stream StandardError => inner.StandardError;

    public ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken) => inner.WaitForExitAsync(cancellationToken);

    public ValueTask TerminateAsync(CancellationToken cancellationToken) => inner.TerminateAsync(cancellationToken);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}
