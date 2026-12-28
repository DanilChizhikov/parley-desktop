using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat.Lead;

internal sealed record LeadTaskEntry(Guid Id, string Title, string Brief)
{
    public Guid RequestId { get; init; }
    public string Role { get; init; } = "Worker";
    public bool ReadOnly { get; init; }
    public IReadOnlyList<string> Files { get; init; } = [];
    public IReadOnlyList<Guid> Dependencies { get; init; } = [];
    public LeadTaskStatus Status { get; init; } = LeadTaskStatus.Queued;
    public int Revisions { get; init; }
    public Guid? AgentId { get; init; }
    public Guid? ReviewerId { get; init; }
    public decimal? Context { get; init; }
    public string? Result { get; init; }
    public string? Feedback { get; init; }
    public BackendProfile? Worker { get; init; }
    public bool ContextRetired { get; init; }
    public IReadOnlyList<Guid> RetiredAgents { get; init; } = [];
}
