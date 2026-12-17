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
        var trace = ClaudeTrace.Open();
        if (launch.Facts is null && trace is null)
        {
            return process;
        }

        trace?.Record("start", string.Join(' ', extended.Arguments.Select(argument => argument.StartsWith("--settings=", StringComparison.Ordinal)
            ? "--settings=…" : argument)));
        Action<string> observe = launch.Facts is { } facts
            ? line =>
            {
                trace?.Record("out", line);
                facts.Accept(line);
            }
            : line => trace!.Record("out", line);
        var output = new LineTapStream(process.StandardOutput, observe);
        var input = trace is null ? null : new WriteTapStream(process.StandardInput, line => trace.Record("in", line));
        return new ObservedRunningProcess(process, output, input, trace);
    }
}
