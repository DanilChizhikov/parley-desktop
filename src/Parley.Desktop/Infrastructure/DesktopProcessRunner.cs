using System.Diagnostics;
using Parley.Core;

namespace Parley.Desktop.Infrastructure;

internal sealed class DesktopProcessRunner : IProcessRunner, ISynchronousProcessLauncher
{
    public ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prepared = Prepare(request);
        return ValueTask.FromResult(prepared.Start(cancellationToken));
    }

    public IPreparedProcessStart Prepare(ProcessRequest request)
    {
        var start = new ProcessStartInfo(request.FileName)
        {
            WorkingDirectory = request.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        for (var i = 0; i < request.Arguments.Count; i++)
        {
            start.ArgumentList.Add(request.Arguments[i]);
        }

        foreach (var entry in request.Environment)
        {
            if (entry.Value is null)
            {
                start.Environment.Remove(entry.Key);
            }
            else
            {
                start.Environment[entry.Key] = entry.Value;
            }
        }

        return new DesktopPreparedProcess(start);
    }
}
