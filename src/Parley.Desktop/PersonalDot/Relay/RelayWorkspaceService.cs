using CoreDot = global::Parley.Core.PersonalDot;
using System.Text;
using Parley.Core;

namespace Parley.Desktop.PersonalDot.Relay;

internal sealed class RelayWorkspaceService : IDotViewService, IDisposable
{
    private readonly RelayWorkspaceStore _store;
    private readonly CoreDot.IDotRelayTransport _relay;
    private readonly CoreDot.DotWorkspace _workspace;
    private readonly IDisposable? _transportOwner;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private Guid? _pollAfter;
    private volatile PollFailure? _pollError;
    private sealed record PollFailure(Guid Revision, string Key);

    internal RelayWorkspaceService(RelayWorkspaceStore store, CoreDot.IDotRelayTransport relay, IDisposable? transportOwner = null)
    {
        _store = store;
        _relay = relay;
        _transportOwner = transportOwner;
        _workspace = new CoreDot.DotWorkspace(store, relay);
    }

    internal static RelayWorkspaceService CreateLive(RelayWorkspaceStore store, ISecretStore secrets, HttpMessageHandler? syntheticHandler = null)
    {
        var handler = new RelayAuthorityHandler(store, syntheticHandler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        var invoker = new HttpMessageInvoker(handler);
        return new RelayWorkspaceService(store, new CoreDot.DotHttpsRelayTransport(invoker, secrets), invoker);
    }

    private sealed class RelayAuthorityHandler(RelayWorkspaceStore store, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            store.CheckWireAdmission();
            cancellationToken.ThrowIfCancellationRequested();
            return base.SendAsync(request, cancellationToken);
        }
    }

    public Task<DotWorkspaceState> ReadAsync(CancellationToken token) => Task.Run(() => ReadCoreAsync(token), token);

    private async Task<DotWorkspaceState> ReadCoreAsync(CancellationToken token, Guid? expectedRevision = null)
    {
        var (configuration, rows) = await _store.ReadAllAsync(token, expectedRevision).ConfigureAwait(false);
        return Project(configuration, rows, token);
    }

    private DotWorkspaceState Project(RelayConfiguration configuration, IReadOnlyList<RelayConversation> rows, CancellationToken token)
    {
        var conversations = new List<DotConversation>(rows.Count);
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            conversations.Add(RelayViewProjection.Project(row, configuration));
        }
        var failure = _pollError;
        return new DotWorkspaceState
        {
            Settings = new DotConnectionSettings { Enabled = configuration.Enabled, RelayEndpoint = configuration.Endpoint, CredentialReference = configuration.Reference, RelaySiteAuthorization = configuration.SiteAuthorization },
            ConnectionRevision = configuration.Revision, ConnectionVerified = configuration.Verified,
            Conversations = conversations, PollError = failure?.Revision == configuration.Revision ? failure.Key : null
        };
    }

    internal Task<DotWorkspaceState> EnsurePermanentAsync(CancellationToken token) => Task.Run(async () =>
    {
        await _store.EnsurePermanentAsync(token).ConfigureAwait(false);
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }, token);

    internal Task<DotWorkspaceState> DeleteConversationAsync(Guid id, CancellationToken token) => Task.Run(async () =>
    {
        await _store.DeleteAsync(id, token).ConfigureAwait(false);
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }, token);

    public Task<DotConversation> CreateConversationAsync(string title, CancellationToken token) =>
        Task.Run(() => CreateConversationAsyncCore(title, token), token);

    private async Task<DotConversation> CreateConversationAsyncCore(string title, CancellationToken token)
    {
        RequireTitle(title);
        var row = await _store.CreateAsync(title.Trim(), token).ConfigureAwait(false);
        return RelayViewProjection.Project(row, RelayConfiguration.Empty);
    }

    public Task<DotWorkspaceState> RenameConversationAsync(DotRenameRequest request, CancellationToken token) =>
        Task.Run(() => RenameConversationAsyncCore(request, token), token);

    private async Task<DotWorkspaceState> RenameConversationAsyncCore(DotRenameRequest request, CancellationToken token)
    {
        RequireTitle(request.Title);
        await _store.RenameAsync(request.ConversationId, request.Title.Trim(), token).ConfigureAwait(false);
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }

    public Task<DotWorkspaceState> SaveSettingsAsync(DotConnectionSettings settings, Func<CancellationToken, Task>? saveCredential, CancellationToken token) =>
        Task.Run(() => SaveSettingsAsyncCore(settings, saveCredential, token), token);

    private async Task<DotWorkspaceState> SaveSettingsAsyncCore(DotConnectionSettings settings, Func<CancellationToken, Task>? saveCredential, CancellationToken token)
    {
        if (!ValidEndpoint(settings.RelayEndpoint) || string.IsNullOrWhiteSpace(settings.CredentialReference) || saveCredential is null)
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.InvalidInput);
        var saved = await _store.ChangeConfigurationAsync(async (prior, currentToken) =>
        {
            if (settings.CredentialReference == prior.Reference) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Conflict);
            await saveCredential(currentToken).ConfigureAwait(false);
            return new RelayConfiguration(Guid.NewGuid(), settings.RelayEndpoint, settings.CredentialReference, true, false) { SiteAuthorization = settings.RelaySiteAuthorization };
        }, token).ConfigureAwait(false);
        _pollError = null;
        return await ReadCoreAsync(token, saved.Revision).ConfigureAwait(false);
    }

    public Task<DotWorkspaceState> DisconnectAsync(CancellationToken token) =>
        Task.Run(() => DisconnectAsyncCore(token), token);

    private async Task<DotWorkspaceState> DisconnectAsyncCore(CancellationToken token)
    {
        await _store.ChangeConfigurationAsync((prior, _) => Task.FromResult(prior with { Enabled = false, Verified = false, Revision = Guid.NewGuid() }), token).ConfigureAwait(false);
        _pollError = null;
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }

    public Task<DotConnectionResult> TestConnectionAsync(string? expectedDraftIdentity, CancellationToken token) =>
        Task.Run(() => TestConnectionAsyncCore(expectedDraftIdentity, token), token);

    private async Task<DotConnectionResult> TestConnectionAsyncCore(string? expectedDraftIdentity, CancellationToken token)
    {
        using var admission = _store.BeginWireAdmission();
        var matched = false;
        var config = await _store.ChangeConfigurationAsync(async (prior, currentToken) =>
        {
            if (!prior.Enabled || expectedDraftIdentity != prior.Revision.ToString("N")) return prior;
            matched = true;
            var scope = new CoreDot.DotScope(Guid.NewGuid(), prior.Revision, Guid.NewGuid());
            var cursor = new CoreDot.DotCursor(scope, 0);
            var verified = false;
            try
            {
                var page = await _relay.ReadEventsAsync(new CoreDot.DotPoll(prior.Connection, cursor), currentToken).ConfigureAwait(false);
                verified = page.After == cursor && page.Events.Count == 0;
            }
            catch (OperationCanceledException) when (currentToken.IsCancellationRequested) { throw; }
            catch (Exception) { }
            return prior with { Verified = verified };
        }, token).ConfigureAwait(false);
        var current = await _store.ReadConfigurationAsync(token, config.Revision).ConfigureAwait(false);
        return new DotConnectionResult(matched && config.Verified && current.Verified);
    }

    public Task<DotWorkspaceState> SendAsync(DotSendRequest request, CancellationToken token) =>
        Task.Run(() => SendAsyncCore(request, token), token);

    private async Task<DotWorkspaceState> SendAsyncCore(DotSendRequest request, CancellationToken token)
    {
        if (request.Attachments.Count > 0 || !string.IsNullOrEmpty(request.ContextText) ||
            string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 32768 || Encoding.UTF8.GetByteCount(request.Text) > 32768 ||
            request.ConversationId == Guid.Empty || request.RequestId == Guid.Empty)
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.InvalidInput);
        var state = await _store.CaptureAsync(request.ConversationId, request.ExpectedSettingsIdentity, token).ConfigureAwait(false);
        var identity = new CoreDot.DotIdentity(state.Scope, request.RequestId, Guid.NewGuid());
        var submission = new CoreDot.DotSubmission(state.Connection, new CoreDot.DotRequest(identity, request.Text));
        using (var admission = _store.BeginWireAdmission())
            await _workspace.SendAsync(submission, token).ConfigureAwait(false);
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }

    public Task<DotWorkspaceState> PollAsync(CancellationToken token) =>
        Task.Run(() => PollAsyncCore(token), token);

    private async Task<DotWorkspaceState> PollAsyncCore(CancellationToken token)
    {
        await _pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (configuration, rows) = await _store.ReadAllAsync(token).ConfigureAwait(false);
            var pending = rows.Where(row => IsPending(row, configuration)).OrderBy(row => row.Id).ToArray();
            var candidate = pending.FirstOrDefault(row => _pollAfter is null || row.Id.CompareTo(_pollAfter.Value) > 0) ?? pending.FirstOrDefault();
            if (candidate is null) return Project(configuration, rows, token);
            _pollAfter = candidate.Id;
            await RefreshAsync(candidate.State!, token).ConfigureAwait(false);
            return await ReadCoreAsync(token).ConfigureAwait(false);
        }
        finally { _pollGate.Release(); }
    }

    internal Task<DotWorkspaceState> PollConversationAsync(Guid id, CancellationToken token) =>
        Task.Run(() => PollConversationAsyncCore(id, token), token);

    private async Task<DotWorkspaceState> PollConversationAsyncCore(Guid id, CancellationToken token)
    {
        await _pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (configuration, rows) = await _store.ReadAllAsync(token).ConfigureAwait(false);
            var row = rows.SingleOrDefault(item => item.Id == id);
            if (row is null || !IsPending(row, configuration)) return Project(configuration, rows, token);
            await RefreshAsync(row.State!, token).ConfigureAwait(false);
            return await ReadCoreAsync(token).ConfigureAwait(false);
        }
        finally { _pollGate.Release(); }
    }

    public Task<DotWorkspaceState> ReconcileAsync(Guid requestId, CancellationToken token) =>
        Task.Run(() => ReconcileAsyncCore(requestId, token), token);

    private async Task<DotWorkspaceState> ReconcileAsyncCore(Guid requestId, CancellationToken token)
    {
        await _pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var (configuration, rows) = await _store.ReadAllAsync(token).ConfigureAwait(false);
            var row = rows.SingleOrDefault(item => item.State?.Current?.Request.Identity.RequestId == requestId);
            if (row is null || !IsPending(row, configuration)) return Project(configuration, rows, token);
            await RefreshAsync(row.State!, token).ConfigureAwait(false);
            return await ReadCoreAsync(token).ConfigureAwait(false);
        }
        finally { _pollGate.Release(); }
    }

    internal Task<DotWorkspaceState> ArchiveAsync(Guid id, CancellationToken token) =>
        Task.Run(() => ArchiveAsyncCore(id, token), token);

    private async Task<DotWorkspaceState> ArchiveAsyncCore(Guid id, CancellationToken token)
    {
        var (configuration, rows) = await _store.ReadAllAsync(token).ConfigureAwait(false);
        var row = rows.SingleOrDefault(item => item.Id == id);
        if (row?.State is { Events.Count: > 0 } state && IsCurrent(state, configuration))
        {
            var poll = new CoreDot.DotPoll(state.Connection, state.Cursor);
            await _workspace.ArchiveAsync(new CoreDot.DotArchiveRequest(poll, state.Cursor.Sequence), token).ConfigureAwait(false);
            _pollError = null;
        }
        return await ReadCoreAsync(token).ConfigureAwait(false);
    }

    private async Task RefreshAsync(CoreDot.DotWorkspaceState state, CancellationToken token)
    {
        try
        {
            using (var admission = _store.BeginWireAdmission())
                await _workspace.RefreshAsync(new CoreDot.DotPoll(state.Connection, state.Cursor), token).ConfigureAwait(false);
            _pollError = null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (CoreDot.DotRelayException error) { _pollError = new PollFailure(state.Connection.Revision, error.Failure == CoreDot.DotRelayFailure.Capacity ? "RelayArchiveRequired" : "PollFailed"); }
    }

    private static bool IsPending(RelayConversation row, RelayConfiguration config) => row.State is { Current.State: not CoreDot.DotDeliveryState.ReplyReceived } state &&
        state.Current != null && IsCurrent(state, config);
    private static bool IsCurrent(CoreDot.DotWorkspaceState state, RelayConfiguration config) => config.Enabled && config.Verified && state.Connection.Revision == config.Revision;
    public Task<DotWorkspaceState> AcceptReplyAsync(DotAcceptReplyRequest request, CancellationToken token) => throw new NotSupportedException();
    public Task<DotWorkspaceState> AbandonUncertainAsync(Guid requestId, CancellationToken token) => throw new NotSupportedException();
    private static void RequireTitle(string title)
    {
        if (!DotWorkspaceRules.Text(title, 256) || string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Conversation title required.");
    }
    internal static bool ValidEndpoint(string text) => Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath.EndsWith('/') && uri.AbsoluteUri.Length <= 2048;
    public void Dispose()
    {
        if (_relay is IDisposable resource) resource.Dispose();
        _transportOwner?.Dispose();
        _pollGate.Dispose();
        _store.Dispose();
    }
}
