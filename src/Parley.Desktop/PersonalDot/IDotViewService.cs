namespace Parley.Desktop.PersonalDot;

internal interface IDotViewService
{
    Task<DotWorkspaceState> ReadAsync(CancellationToken token);
    Task<DotConversation> CreateConversationAsync(string title, CancellationToken token);
    Task<DotWorkspaceState> RenameConversationAsync(DotRenameRequest request, CancellationToken token);
    Task<DotWorkspaceState> SaveSettingsAsync(DotConnectionSettings settings, Func<CancellationToken, Task>? saveCredential, CancellationToken token);
    Task<DotConnectionResult> TestConnectionAsync(string? expectedDraftIdentity, CancellationToken token);
    Task<DotWorkspaceState> DisconnectAsync(CancellationToken token);
    Task<DotWorkspaceState> SendAsync(DotSendRequest request, CancellationToken token);
    Task<DotWorkspaceState> PollAsync(CancellationToken token);
    Task<DotWorkspaceState> ReconcileAsync(Guid requestId, CancellationToken token);
    Task<DotWorkspaceState> AcceptReplyAsync(DotAcceptReplyRequest request, CancellationToken token);
    Task<DotWorkspaceState> AbandonUncertainAsync(Guid requestId, CancellationToken token);
}
