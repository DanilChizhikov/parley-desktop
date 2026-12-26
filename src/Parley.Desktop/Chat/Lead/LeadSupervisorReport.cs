using Parley.Core;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadSupervisorReport(TurnStatus Status, IReadOnlyList<LeadTaskEntry>? Plan, string Reply)
{
    internal string? Error { get; init; }
}
