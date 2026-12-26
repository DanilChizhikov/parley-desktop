namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadSnapshot(LeadSettings Settings)
{
    public Guid? Generation { get; init; }
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<LeadRequestEntry> Requests { get; init; } = [];
    public IReadOnlyList<LeadTaskEntry> Tasks { get; init; } = [];

    internal LeadSnapshot AsInterrupted()
    {
        var requests = Requests.Select(item => item.Planning
            ? item with { Planning = false, Error = "Planning was interrupted. Retry from the ledger." } : item).ToArray();
        var tasks = Tasks.Select(item => item.Status is LeadTaskStatus.Running or LeadTaskStatus.Review
            ? item with { Status = LeadTaskStatus.Blocked, Feedback = "Execution was interrupted. Inspect the agent before retrying." }
            : item).ToArray();
        return this with { Enabled = false, Requests = requests, Tasks = tasks };
    }
}
