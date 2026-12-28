using System.Diagnostics;
using Parley.Core;

namespace Parley.Desktop.Infrastructure;

internal sealed class DesktopPreparedProcess(ProcessStartInfo start) : IPreparedProcessStart
{
    public IRunningProcess Start(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start process.");
        return new DesktopRunningProcess(process);
    }
}
