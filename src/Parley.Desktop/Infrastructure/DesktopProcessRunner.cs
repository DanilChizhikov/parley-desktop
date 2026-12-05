using System.Diagnostics;
using Parley.Core;

namespace Parley.Desktop.Infrastructure;

internal sealed class DesktopProcessRunner : IProcessRunner
{
    public ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start process.");
        IRunningProcess running = new DesktopRunningProcess(process);
        return ValueTask.FromResult(running);
    }
}
