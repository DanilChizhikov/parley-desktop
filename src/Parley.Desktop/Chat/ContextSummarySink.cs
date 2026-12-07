using System.Text;
using Parley.Core;

namespace Parley.Desktop.Chat;

internal sealed class ContextSummarySink : IAgentSink
{
    private readonly StringBuilder _output = new();

    public ValueTask PublishAsync(BackendEvent message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (message is TextDelta text)
        {
            _output.Append(text.Text);
        }
        else if (message is ToolStarted)
        {
            throw UnexpectedTool();
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<ApprovalDecision> RequestApprovalAsync(ToolCall call, CancellationToken cancellationToken) =>
        ValueTask.FromException<ApprovalDecision>(UnexpectedTool());

    internal string ReadSummary()
    {
        var summary = _output.ToString().Trim();
        return summary.Length > 0 ? summary : throw new InvalidOperationException("The provider returned an empty summary.");
    }

    private static InvalidOperationException UnexpectedTool() => new("The summary provider requested a tool.");
}
