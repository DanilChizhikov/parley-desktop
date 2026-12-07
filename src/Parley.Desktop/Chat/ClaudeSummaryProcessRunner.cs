using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ClaudeSummaryProcessRunner(IProcessRunner inner) : IProcessRunner
{
    public ValueTask<IRunningProcess> StartAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var arguments = request.Arguments.Append("--no-session-persistence");
        var summary = new ProcessRequest(request.FileName, arguments, request.WorkingDirectory);
        summary = summary.WithEnvironment(request.Environment);
        return inner.StartAsync(summary, cancellationToken);
    }
}
