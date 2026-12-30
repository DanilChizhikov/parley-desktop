using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Microsoft.Win32.SafeHandles;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;
using Parley.Core;
using CoreDot = global::Parley.Core.PersonalDot;

namespace Parley.Desktop.PersonalDot.Relay;

internal sealed record RelayConfiguration(Guid Revision, string Endpoint, string Reference, bool Enabled, bool Verified)
{
    internal static RelayConfiguration Empty { get; } = new(Guid.Empty, "", "", false, false);
    public bool SiteAuthorization { get; init; }
    [JsonIgnore] internal CoreDot.DotConnection Connection => new(Revision, new Uri(Endpoint), Reference)
    { BearerHeaderName = SiteAuthorization ? "OAI-Sites-Authorization" : "Authorization" };
}

internal sealed record RelayConversation(Guid Id, string Title, DateTimeOffset UpdatedAt, CoreDot.DotWorkspaceState? State,
    IReadOnlyList<CoreDot.DotEvent> Archived, IReadOnlyDictionary<string, DateTimeOffset> ObservedAt)
{
    public bool IsPermanent { get; init; }
}

internal sealed class RelayWorkspaceStore : CoreDot.IDotWorkspaceStore, IDisposable
{
    // Reserve an extra slot for the pinned local conversation.
    private const int MaximumOrdinaryRows = 256;
    private const int MaximumRows = MaximumOrdinaryRows + 1;
    private const int MaximumArchived = 4096;
    private const long MaximumBytes = 64L * 1024 * 1024;
    private readonly string _root;
    private readonly string _parent;
    private readonly object _directoryGate = new();
    private MacProfileEntry? _macParent;
    private MacProfileEntry? _macRoot;
    private bool _disposed;
    private readonly AsyncLocal<WireAdmission?> _wire = new();
    private readonly ISessionFileLocks _locks;
    private readonly Action? _authority;
    private static readonly JsonSerializerSettings Json = new() { MaxDepth = 32, TypeNameHandling = TypeNameHandling.None };

    internal RelayWorkspaceStore(string directory, ISessionFileLocks locks, Action? authority = null)
    {
        _parent = WorkspacePaths.Normalize(directory);
        _root = Path.Combine(_parent, "personal-dot-relay-v1");
        _locks = locks;
        _authority = authority;
    }

    internal async Task<(RelayConfiguration Configuration, IReadOnlyList<RelayConversation> Rows)> ReadAllAsync(CancellationToken token, Guid? expectedRevision = null)
    {
        using var admission = await AcquireAsync("configuration", token);
        using var data = await AcquireAsync("data", token);
        var configuration = ReadConfiguration();
        if (expectedRevision is { } revision && configuration.Revision != revision)
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        return (configuration, ReadRows(token));
    }

    internal async Task<RelayConfiguration> ReadConfigurationAsync(CancellationToken token, Guid? expectedRevision = null)
    {
        using var admission = await AcquireAsync("configuration", token);
        var configuration = ReadConfiguration();
        token.ThrowIfCancellationRequested();
        if (expectedRevision is { } revision && configuration.Revision != revision)
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        return configuration;
    }

    internal async Task<RelayConversation> CreateAsync(string title, CancellationToken token)
    {
        using var admission = await AcquireAsync("configuration", token);
        using var data = await AcquireAsync("data", token);
        var ids = RowIds();
        if (ids.Length >= MaximumRows || ids.Length == MaximumOrdinaryRows && !ReadRows(token).Any(row => row.IsPermanent))
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
        var row = new RelayConversation(Guid.NewGuid(), title, DateTimeOffset.UtcNow, null, [], new Dictionary<string, DateTimeOffset>());
        SaveRow(row, token);
        return row;
    }

    internal async Task EnsurePermanentAsync(CancellationToken token)
    {
        using var admission = await AcquireAsync("configuration", token);
        using var data = await AcquireAsync("data", token);
        if (ReadRows(token).Any(row => row.IsPermanent)) return;
        // New randomly assigned id per profile: the relay binds conversation ids.
        var row = new RelayConversation(Guid.NewGuid(), "Personal Dot", DateTimeOffset.UtcNow, null, [], new Dictionary<string, DateTimeOffset>()) { IsPermanent = true };
        SaveRow(row, token, () => { RequireHeld(admission); RequireHeld(data); token.ThrowIfCancellationRequested(); });
    }

    private IReadOnlyList<RelayConversation> ReadRows(CancellationToken token)
    {
        var ids = RowIds();
        long total = 0;
        var rows = new List<RelayConversation>(ids.Length);
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            total += FileLength(RowPath(id));
            if (total > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
            rows.Add(ReadRow(id));
        }
        token.ThrowIfCancellationRequested();
        if (rows.Count(row => row.IsPermanent) > 1 || rows.Count(row => !row.IsPermanent) > MaximumOrdinaryRows)
            throw new InvalidDataException("Invalid Dot conversation storage.");
        return rows;
    }

    internal async Task RenameAsync(Guid id, string title, CancellationToken token)
    {
        using var rowLock = await AcquireAsync(RowLock(id), token);
        using var data = await AcquireAsync("data", token);
        var row = ReadRow(id);
        if (row.IsPermanent) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.InvalidInput);
        SaveRow(row with { Title = title }, token);
    }

    internal async Task DeleteAsync(Guid id, CancellationToken token)
    {
        if (id == Guid.Empty) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.InvalidInput);
        // Same ownership protocol as send/poll; recheck durable state once no writer can enter.
        using var rowLock = await AcquireOwnedAsync(id, token);
        using var data = await AcquireAsync("data", token);
        var path = RowPath(id);
        if (_macRoot is { } root)
        {
            var name = Path.GetFileName(path);
            using var entry = root.OpenChild(name) ?? throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            RelayConversation row;
            using (var input = new FileStream(new SafeFileHandle(entry.Handle.DangerousGetHandle(), ownsHandle: false), FileAccess.Read))
                row = ValidateRow(id, Decode<RelayConversation>(input));
            RequireDeletable(row);
            RequireDeleteAuthority();
            entry.RequireSame();
            root.RemovePrivateChild(name, entry);
            using var remaining = root.OpenChild(name);
            if (remaining is not null) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            root.Sync();
        }
        else
        {
            RequireDeletable(ReadRow(id));
            RequireDeleteAuthority();
            RegularPath.Check(path, directory: false);
            File.Delete(path);
            CheckDirectory();
            if (!OperatingSystem.IsWindows()) SyncDirectory();
        }
        // Never unlink the ownership-lock file: a waiter may still hold its descriptor.
        void RequireDeleteAuthority()
        {
            token.ThrowIfCancellationRequested();
            CheckDirectory();
            RequireHeld(rowLock);
            RequireHeld(data);
            token.ThrowIfCancellationRequested();
        }
    }

    private static void RequireDeletable(RelayConversation row)
    {
        if (row.IsPermanent) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.InvalidInput);
        if (row.State?.Current is { State: not CoreDot.DotDeliveryState.ReplyReceived })
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Busy);
    }

    internal async Task<RelayConfiguration> ChangeConfigurationAsync(Func<RelayConfiguration, CancellationToken, Task<RelayConfiguration>> change, CancellationToken token)
    {
        using var admission = await AcquireAsync("configuration", token);
        var held = new List<IDisposable>();
        try
        {
            // No new Core lease can enter while configuration admission is held.
            // Existing Core operations need only the separate data lock to finish.
            foreach (var id in RowIds().Order()) held.Add(await AcquireAsync(RowLock(id), token));
            var prior = ReadConfiguration();
            _wire.Value?.BindConfiguration(admission, prior);
            var next = await change(prior, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (next != prior)
            {
                using var data = await AcquireAsync("data", token);
                void RequireCommit()
                {
                    token.ThrowIfCancellationRequested();
                    CheckDirectory();
                    RequireHeld(admission);
                    RequireHeld(data);
                    foreach (var lease in held) RequireHeld(lease);
                    if (ReadConfiguration() != prior) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
                    token.ThrowIfCancellationRequested();
                }
                RequireCommit();
                Save(ConfigurationPath, next, token, RequireCommit);
            }
            return next;
        }
        finally
        {
            for (var i = held.Count - 1; i >= 0; i--) held[i].Dispose();
        }
    }

    internal async Task<CoreDot.DotWorkspaceState> CaptureAsync(Guid id, string expectedIdentity, CancellationToken token)
    {
        using var lease = await AcquireOwnedAsync(id, token);
        var config = ReadConfiguration();
        if (!config.Enabled || !config.Verified || expectedIdentity != config.Revision.ToString("N"))
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        using var data = await AcquireAsync("data", token);
        var row = ReadRow(id);
        if (row.State is { } existing)
        {
            RequireCurrent(existing, config);
            return existing;
        }
        var scope = new CoreDot.DotScope(id, config.Revision, Guid.NewGuid());
        var state = CoreDot.DotWorkspaceState.Create(scope, config.Connection);
        SaveRow(row with { State = state }, token);
        return state;
    }

    public async ValueTask<CoreDot.IDotWorkspaceLease> OpenAsync(CoreDot.DotScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var held = await AcquireOwnedAsync(scope.ConversationId, cancellationToken);
        try
        {
            var config = ReadConfiguration();
            var row = ReadRow(scope.ConversationId);
            var state = row.State;
            if (state is null || state.Scope != scope) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            RequireCurrent(state, config);
            var proof = _wire.Value;
            proof?.BindConversation(held, state);
            return new Lease(this, state.Scope, held, row.Archived, proof);
        }
        catch { held.Dispose(); throw; }
    }

    private static void RequireCurrent(CoreDot.DotWorkspaceState state, RelayConfiguration config)
    {
        if (!config.Enabled || !config.Verified || state.Connection != config.Connection)
            throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
    }

    private async Task<IDisposable> AcquireOwnedAsync(Guid id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            using (await AcquireAsync("configuration", timeout.Token))
            {
                CheckDirectory();
                var owned = TryLock(RowLock(id));
                if (owned != null) return owned;
            }
            await Task.Delay(35, timeout.Token).ConfigureAwait(false);
        }
    }

    private async Task<IDisposable> AcquireAsync(string name, CancellationToken token)
    {
        PrepareDirectory();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            CheckDirectory();
            if (TryLock(name) is { } owned) return owned;
            await Task.Delay(35, timeout.Token).ConfigureAwait(false);
        }
    }

    private void PrepareDirectory()
    {
        lock (_directoryGate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(RelayWorkspaceStore));
            _authority?.Invoke();
            if (OperatingSystem.IsMacOS())
            {
                if (_macRoot is null)
                {
                    if (!Directory.Exists(_parent)) Directory.CreateDirectory(_parent);
                    RegularPath.Check(_parent, directory: true);
                    var parent = MacProfileEntry.Owned(_parent, directory: true);
                    try { _macRoot = parent.OpenOrCreatePrivateDirectory("personal-dot-relay-v1"); _macParent = parent; }
                    catch { parent.Dispose(); throw; }
                }
            }
            else
            {
                if (!Directory.Exists(_parent)) Directory.CreateDirectory(_parent);
                RegularPath.Check(_parent, directory: true);
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_root);
                else Directory.CreateDirectory(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            CheckDirectory();
        }
    }

    internal void CheckDirectory()
    {
        _authority?.Invoke();
        if (_disposed) throw new ObjectDisposedException(nameof(RelayWorkspaceStore));
        if (OperatingSystem.IsMacOS())
        {
            (_macParent ?? throw new IOException("Missing private relay directory.")).RequireSame();
            (_macRoot ?? throw new IOException("Missing private relay directory.")).RequireSame();
        }
        else RegularPath.Check(_root, directory: true);
    }

    internal IDisposable BeginWireAdmission()
    {
        if (_wire.Value is not null) throw new InvalidOperationException("Nested relay wire admission is unavailable.");
        var proof = new WireAdmission(this);
        _wire.Value = proof;
        return proof;
    }

    internal void CheckWireAdmission()
    {
        CheckDirectory();
        var proof = _wire.Value ?? throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        proof.Check();
    }

    private sealed class WireAdmission(RelayWorkspaceStore owner) : IDisposable
    {
        private IDisposable? _held;
        private RelayConfiguration? _configuration;
        private CoreDot.DotWorkspaceState? _conversation;
        private bool _disposed;

        internal void BindConfiguration(IDisposable held, RelayConfiguration configuration)
        {
            RequireUnbound();
            _held = held;
            _configuration = configuration;
        }

        internal void BindConversation(IDisposable held, CoreDot.DotWorkspaceState state)
        {
            RequireUnbound();
            _held = held;
            _conversation = state;
        }

        internal void UpdateConversation(CoreDot.DotWorkspaceState state)
        {
            if (_disposed || _conversation?.Scope != state.Scope) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            _conversation = state;
        }

        private void RequireUnbound()
        {
            if (_disposed || _held != null) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        }

        internal void Check()
        {
            if (_disposed || _held is null) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            CheckHeld();
            var current = owner.ReadConfiguration();
            if (_configuration is { } configuration)
            {
                if (current != configuration || !current.Enabled) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            }
            else if (_conversation is { } state)
            {
                RequireCurrent(state, current);
                var persisted = owner.ReadRow(state.Scope.ConversationId).State;
                if (persisted?.Scope != state.Scope || persisted.Revision != state.Revision || persisted.Connection != state.Connection)
                    throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            }
            else throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            CheckHeld();
            owner.CheckDirectory();
        }

        private void CheckHeld()
        {
            if (_held is MacProfileEntry entry) entry.RequireSame();
            else if (OperatingSystem.IsMacOS()) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            // On other hosts the platform's existing file lock owns the descriptor for this scope.
        }

        public void Dispose()
        {
            _disposed = true;
            _held = null;
            if (ReferenceEquals(owner._wire.Value, this)) owner._wire.Value = null;
        }
    }

    private static void RequireHeld(IDisposable held)
    {
        if (held is MacProfileEntry entry)
        {
            try { entry.RequireSame(); }
            catch (IOException) { throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost); }
        }
        else if (OperatingSystem.IsMacOS()) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
    }

    private IDisposable? TryLock(string name)
    {
        CheckDirectory();
        if (_macRoot is { } root) return root.TryLockChild(name + ".lock");
        var path = LockPath(name);
        RequireRegularIfPresent(path);
        var held = _locks.TryAcquire(path);
        if (held is null) return null;
        try { CheckDirectory(); RegularPath.Check(path, directory: false); return held; }
        catch { held.Dispose(); throw; }
    }

    private static void RequireRegularIfPresent(string path)
    {
        try { RegularPath.Check(path, directory: false); }
        catch (FileNotFoundException) { }
    }

    private string[] Entries(string pattern)
    {
        CheckDirectory();
        var found = Directory.EnumerateFiles(_root, pattern).Take(3 * MaximumRows + 16).ToArray();
        CheckDirectory();
        if (found.Length >= 3 * MaximumRows + 16) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
        return found;
    }

    private long FileLength(string path)
    {
        CheckDirectory();
        if (_macRoot is { } root)
        {
            using var entry = root.OpenChild(Path.GetFileName(path)) ?? throw new IOException("Missing Dot entry.");
            return RandomAccess.GetLength(entry.Handle);
        }
        using var input = RegularFileRead.Open(path);
        return input.Length;
    }

    public void Dispose()
    {
        lock (_directoryGate)
        {
            if (_disposed) return;
            _disposed = true;
            _macRoot?.Dispose();
            _macParent?.Dispose();
        }
    }

    private string ConfigurationPath => Path.Combine(_root, "configuration.json");
    private static string RowLock(Guid id) => "conversation-" + id.ToString("N");
    private string LockPath(string name) => Path.Combine(_root, name + ".lock");
    private string RowPath(Guid id) => Path.Combine(_root, RowLock(id) + ".json");
    private RelayConfiguration ReadConfiguration() => Read<RelayConfiguration>(ConfigurationPath) ?? RelayConfiguration.Empty;
    private Guid[] RowIds() => Entries("conversation-*.json").Take(MaximumRows + 1)
        .Select(path => Guid.ParseExact(Path.GetFileNameWithoutExtension(path)[13..], "N")).ToArray() is { Length: <= MaximumRows } ids
        ? ids : throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
    private RelayConversation ReadRow(Guid id)
    {
        var row = Read<RelayConversation>(RowPath(id)) ?? throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
        return ValidateRow(id, row);
    }

    private static RelayConversation ValidateRow(Guid id, RelayConversation row)
    {
        if (row.Id != id || row.Archived is null || row.Archived.Count > MaximumArchived || row.ObservedAt is null ||
            row.State is null && row.Archived.Count != 0 ||
            row.State is { } state && (state.Scope.ConversationId != id || state.ArchivedThrough != row.Archived.Count ||
                !ValidArchive(row, state)))
            throw new InvalidDataException("Invalid Dot conversation storage.");
        return row;
    }

    internal static string RequestObservation(Guid id) => "request:" + id.ToString("N");
    internal static string EventObservation(Guid id) => "event:" + id.ToString("N");

    private static bool ValidArchive(RelayConversation row, CoreDot.DotWorkspaceState state)
    {
        var order = state.Attempts.Select((attempt, index) => (attempt, index)).ToDictionary(pair => pair.attempt.Request.Identity);
        var seenIds = new HashSet<Guid>();
        var replies = new HashSet<CoreDot.DotIdentity>();
        long sequence = 0;
        var previous = -1;
        foreach (var item in row.Archived.Concat(state.Events))
        {
            if (item is null || item.Sequence != ++sequence || item.EventId == Guid.Empty || !seenIds.Add(item.EventId) ||
                !order.TryGetValue(item.Identity, out var match) || match.index < previous || replies.Contains(item.Identity) ||
                !ValidEvent(item) || !row.ObservedAt.ContainsKey(EventObservation(item.EventId))) return false;
            previous = match.index;
            if (item.Kind == CoreDot.DotEventKind.Reply && (match.attempt.Reply is not { } reply || !SameEvent(item, reply) || !replies.Add(item.Identity))) return false;
        }
        return state.Attempts.All(attempt => row.ObservedAt.ContainsKey(RequestObservation(attempt.Request.Identity.RequestId)) &&
            (attempt.Reply is null || replies.Contains(attempt.Request.Identity)));
    }

    private static bool ValidEvent(CoreDot.DotEvent item)
    {
        if (item.Kind is CoreDot.DotEventKind.Progress or CoreDot.DotEventKind.Reply)
            return item.Report is null && ValidText(item.Text, 16 * 1024);
        if (item.Kind != CoreDot.DotEventKind.Report || item.Text is not null || item.Report is not { Nodes: { Count: > 0 and <= 64 } nodes })
            return false;
        var mapped = new Dictionary<Guid, CoreDot.DotTaskNode>();
        var roots = 0;
        foreach (var node in nodes)
        {
            if (node is null || node.Id == Guid.Empty || node.ParentId == node.Id || !ValidText(node.Label, 512) ||
                !Enum.IsDefined(node.Status) || !mapped.TryAdd(node.Id, node)) return false;
            if (node.ParentId is null) roots++;
        }
        if (roots != 1) return false;
        foreach (var node in nodes)
        {
            var parent = node.ParentId;
            var steps = 0;
            while (parent is { } id)
            {
                if (++steps >= nodes.Count || !mapped.TryGetValue(id, out var ancestor)) return false;
                parent = ancestor.ParentId;
            }
        }
        return true;
    }

    private static bool ValidText(string? text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0')) return false;
        try { return new System.Text.UTF8Encoding(false, true).GetByteCount(text) <= limit; }
        catch (System.Text.EncoderFallbackException) { return false; }
    }

    private static bool SameEvent(CoreDot.DotEvent left, CoreDot.DotEvent right) => left.Identity == right.Identity && left.EventId == right.EventId &&
        left.Sequence == right.Sequence && left.Kind == right.Kind && left.Text == right.Text &&
        (left.Report is null ? right.Report is null : right.Report is not null && left.Report.Nodes.SequenceEqual(right.Report.Nodes));

    private T? Read<T>(string path) where T : class
    {
        CheckDirectory();
        if (_macRoot is { } root)
        {
            using var entry = root.OpenChild(Path.GetFileName(path));
            if (entry is null) return null;
            using var input = new FileStream(new SafeFileHandle(entry.Handle.DangerousGetHandle(), ownsHandle: false), FileAccess.Read);
            var result = Decode<T>(input);
            entry.RequireSame(); CheckDirectory();
            return result;
        }
        try
        {
            using var input = RegularFileRead.Open(path);
            var result = Decode<T>(input);
            CheckDirectory();
            return result;
        }
        catch (FileNotFoundException) { return null; }
    }

    private static T Decode<T>(Stream input) where T : class
    {
        if (input.Length > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
        using var text = new StreamReader(input, new System.Text.UTF8Encoding(false, true), leaveOpen: true);
        using var json = new JsonTextReader(text) { MaxDepth = 32 };
        var result = Newtonsoft.Json.JsonSerializer.Create(Json).Deserialize<T>(json) ?? throw new InvalidDataException("Invalid Dot relay storage.");
        if (json.Read()) throw new InvalidDataException("Invalid trailing Dot relay storage.");
        return result;
    }

    private void SaveRow(RelayConversation row, CancellationToken token, Action? requireCommit = null) => Save(RowPath(row.Id), row, token, requireCommit);

    private void Save<T>(string path, T value, CancellationToken token, Action? requireCommit = null)
    {
        CheckDirectory();
        if (_macRoot is { } root) { SaveMac(root, path, value, token, requireCommit); return; }
        RequireRegularIfPresent(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        var exists = false;
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporary, options))
            {
                exists = true;
                using (var text = new StreamWriter(output, new System.Text.UTF8Encoding(false, true), leaveOpen: true))
                using (var json = new JsonTextWriter(text) { CloseOutput = false })
                    Newtonsoft.Json.JsonSerializer.Create(Json).Serialize(json, value);
                if (output.Length > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
                output.Flush(true);
            }
            // Bound all durable history, not just any single conversation.
            var total = Entries("*.json").Where(file => file != path).Sum(FileLength);
            if (total + new FileInfo(temporary).Length > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
            token.ThrowIfCancellationRequested();
            CheckDirectory();
            RequireRegularIfPresent(path);
            requireCommit?.Invoke();
            DurableReplace(temporary, path);
            exists = false;
        }
        finally { if (exists && File.Exists(temporary)) File.Delete(temporary); }
    }

    private void SaveMac<T>(MacProfileEntry root, string path, T value, CancellationToken token, Action? requireCommit)
    {
        var target = Path.GetFileName(path);
        var temporary = target + "." + Guid.NewGuid().ToString("N");
        using var staged = root.CreatePrivateFile(temporary);
        var replaced = false;
        try
        {
            using (var output = new FileStream(new SafeFileHandle(staged.Handle.DangerousGetHandle(), ownsHandle: false), FileAccess.Write))
            {
                using (var text = new StreamWriter(output, new System.Text.UTF8Encoding(false, true), leaveOpen: true))
                using (var json = new JsonTextWriter(text) { CloseOutput = false })
                    Newtonsoft.Json.JsonSerializer.Create(Json).Serialize(json, value);
                if (output.Length > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
                output.Flush(true);
            }
            staged.RequireSame();
            var total = Entries("*.json").Where(file => file != path).Sum(FileLength);
            if (total + RandomAccess.GetLength(staged.Handle) > MaximumBytes) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.Capacity);
            token.ThrowIfCancellationRequested();
            CheckDirectory();
            requireCommit?.Invoke();
            root.ReplacePrivateChild(temporary, target, staged);
            replaced = true;
        }
        finally
        {
            // A revoked directory must never be traversed to clean a staged file.
            if (!replaced) { CheckDirectory(); root.RemovePrivateChild(temporary, staged); }
        }
    }

    private void DurableReplace(string source, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!MoveFileEx(source, target, 1 | 8)) throw new IOException("Could not commit Dot workspace.");
            return;
        }
        File.Move(source, target, overwrite: true);
        SyncDirectory();
    }

    private void SyncDirectory()
    {
        var descriptor = Open(_root, 0);
        if (descriptor < 0) throw new IOException("Could not confirm Dot workspace durability.");
        try { if (Fsync(descriptor) != 0) throw new IOException("Could not confirm Dot workspace durability."); }
        finally { Close(descriptor); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool MoveFileEx(string source, string target, int flags);
    [DllImport("libc", EntryPoint = "open", SetLastError = true)] private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)] private static extern int Fsync(int descriptor);
    [DllImport("libc", EntryPoint = "close", SetLastError = true)] private static extern int Close(int descriptor);

    private sealed class Lease(RelayWorkspaceStore owner, CoreDot.DotScope scope, IDisposable held, IReadOnlyList<CoreDot.DotEvent> archived, WireAdmission? proof) : CoreDot.IDotWorkspaceLease
    {
        private IDisposable? _held = held;
        private readonly HashSet<Guid> _archived = archived.Select(item => item.EventId).ToHashSet();
        private RelayConversation Read(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_held is null) throw new ObjectDisposedException(nameof(Lease));
            if (_held is MacProfileEntry held) held.RequireSame();
            owner.CheckDirectory();
            var row = owner.ReadRow(scope.ConversationId);
            if (row.State?.Scope != scope) throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            return row;
        }
        public ValueTask<CoreDot.DotWorkspaceState> ReadAsync(CancellationToken token)
        {
            var current = Read(token).State!;
            proof?.UpdateConversation(current);
            return ValueTask.FromResult(current);
        }
        public ValueTask<bool> ContainsArchivedEventAsync(Guid eventId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_held is null) throw new ObjectDisposedException(nameof(Lease));
            if (_held is MacProfileEntry held) held.RequireSame();
            owner.CheckDirectory();
            return ValueTask.FromResult(_archived.Contains(eventId));
        }
        public ValueTask<bool> CompareExchangeAsync(CoreDot.DotWorkspaceChange change, CancellationToken token) => CommitAsync(change, null, token);
        public ValueTask<bool> ArchiveAsync(CoreDot.DotWorkspaceArchive archive, CancellationToken token) => CommitAsync(archive.Change, archive.Prefix, token);
        private async ValueTask<bool> CommitAsync(CoreDot.DotWorkspaceChange change, IReadOnlyList<CoreDot.DotEvent>? prefix, CancellationToken token)
        {
            using var data = await owner.AcquireAsync("data", token);
            var row = Read(token);
            var state = row.State!;
            if (state.Revision != change.ExpectedRevision || change.Next.Revision == state.Revision || change.Next.Scope != scope || change.Next.Connection != state.Connection)
                return false;
            if (prefix is null && change.Next.ArchivedThrough != state.ArchivedThrough) return false;
            var archive = row.Archived;
            if (prefix != null)
            {
                if (prefix.Count == 0 || prefix.Count > state.Events.Count || archive.Count + prefix.Count > MaximumArchived ||
                    !prefix.Zip(state.Events).All(pair => SameEvent(pair.First, pair.Second)) || change.Next.ArchivedThrough != state.ArchivedThrough + prefix.Count ||
                    change.Next.Events.Count != state.Events.Count - prefix.Count ||
                    !change.Next.Events.Zip(state.Events.Skip(prefix.Count)).All(pair => SameEvent(pair.First, pair.Second)) ||
                    !change.Next.Attempts.SequenceEqual(state.Attempts))
                    return false;
                archive = [.. archive, .. prefix];
            }
            var observed = new Dictionary<string, DateTimeOffset>(row.ObservedAt);
            var now = DateTimeOffset.UtcNow;
            foreach (var attempt in change.Next.Attempts) observed.TryAdd(RequestObservation(attempt.Request.Identity.RequestId), now);
            foreach (var item in change.Next.Events) observed.TryAdd(EventObservation(item.EventId), now);
            void RequireCommit()
            {
                RequireHeld(data);
                var actual = Read(token).State!;
                if (actual.Revision != state.Revision || actual.Connection != state.Connection)
                    throw new CoreDot.DotRelayException(CoreDot.DotRelayFailure.AuthorityLost);
            }
            RequireCommit();
            owner.SaveRow(row with { State = change.Next, Archived = archive, ObservedAt = observed, UpdatedAt = now }, token, RequireCommit);
            if (prefix != null) foreach (var item in prefix) _archived.Add(item.EventId);
            proof?.UpdateConversation(change.Next);
            return true;
        }
        public ValueTask DisposeAsync() { Interlocked.Exchange(ref _held, null)?.Dispose(); return ValueTask.CompletedTask; }
    }
}
