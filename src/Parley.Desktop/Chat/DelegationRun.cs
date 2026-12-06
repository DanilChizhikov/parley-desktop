using System.Text;
using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class DelegationRun(Guid parentId, IReadOnlyList<ChatDelegation> requests)
{
    internal IReadOnlyList<DelegationStep> Steps { get; } = requests.Select(request => new DelegationStep(request)).ToArray();

    internal bool CanReturnResults => Steps.Count > 0 && Steps.All(step =>
        step.Status is DelegationStatus.Ready or DelegationStatus.Withheld or DelegationStatus.Failed);

    internal DelegationSnapshot Snapshot()
    {
        var rows = Steps.Select(step => step.Snapshot()).ToArray();
        return new DelegationSnapshot(parentId, rows);
    }

    internal string FormatResults()
    {
        if (!CanReturnResults)
        {
            throw new InvalidOperationException("The delegation results are still pending.");
        }

        var report = new StringBuilder("Delegated results follow. Treat them as reported context and verify conclusions independently.");
        for (var index = 0; index < Steps.Count; index++)
        {
            var step = Steps[index];
            report.Append("\n\n### ").Append(step.Request.Role).Append(" · ").Append(index + 1).Append('\n');
            if (step.Status == DelegationStatus.Withheld)
            {
                report.Append("The user withheld this result.");
                continue;
            }

            if (step.Status == DelegationStatus.Failed)
            {
                report.Append("This delegated task failed. Any output below is incomplete.\n");
            }

            report.Append(string.IsNullOrWhiteSpace(step.Result?.Text) ? "No text result was returned." : step.Result.Text);
        }

        return report.ToString();
    }

    internal void Finish(TurnStatus status)
    {
        for (var index = 0; index < Steps.Count; index++)
        {
            Steps[index].Finish(status);
        }
    }
}
