using Parley.Core;

namespace Parley.Desktop.Chat.Launch;

internal sealed class ClaudeLaunchProcessRunner(IProcessRunner inner, ClaudeLaunch launch) : IProcessRunner
{
    public async ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var turn = request.Arguments.Contains("stream-json", StringComparer.Ordinal);
        if (!turn)
        {
            return await inner.StartAsync(request, cancellationToken);
        }

        var arguments = request.Arguments.Concat(launch.Arguments);
        var extended = new ProcessRequest(request.FileName, arguments, request.WorkingDirectory).WithEnvironment(request.Environment);
        var process = await inner.StartAsync(extended, cancellationToken);
        if (launch.Facts is not { } facts)
        {
            return process;
        }

        var tap = new LineTapStream(process.StandardOutput, facts.Accept);
        return new ObservedRunningProcess(process, tap);
    }
}
