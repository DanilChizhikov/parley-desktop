using Parley.Core;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed record ChatSubmission(string Prompt, BackendProfile Profile, PermissionMode Mode)
{
    internal IReadOnlyList<ChatAttachment> Attachments { get; init; } = [];
    internal ChatOptions Options { get; init; } = new();
    internal string? ProjectInstructions { get; init; }
    internal string? DelegatedContext { get; init; }
    internal string? PresentationPrompt { get; init; }
    internal Guid? LeadRequestId { get; init; }

    /// <summary>Receives a turn Claude started on its own (after background work) instead of sending a prompt.</summary>
    internal bool Continuation { get; init; }
}
