using Parley.Core;
using Parley.Core.Codex;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ChatPersistence(string root, ISessionFileLocks locks, GitWorktrees? worktrees = null)
{
    private readonly FileSessionStore _files = new(root, DesktopFileSystem.Instance);

    internal ChatImageStore Images(Guid session)
    {
        var folder = Path.Combine(root, ".parley", "sessions", session.ToString("D"), "images");
        return new ChatImageStore(folder);
    }

    internal Task<SavedSession> CreateAsync(BackendProfile profile, CancellationToken token,
        (SkillCatalog? Skills, bool UseWorktree, bool ScopedLease) options = default) =>
        CreateCoreAsync(profile, (options, null), token);

    internal Task<SavedSession> CreateWorktreeAsync(BackendProfile profile,
        (SkillCatalog Skills, WorktreeStart Worktree) request, CancellationToken token) =>
        CreateCoreAsync(profile, ((request.Skills, true, true), request.Worktree), token);

    internal async Task<SavedSession> CreateLeadWorkerAsync(BackendProfile profile,
        (SkillCatalog Skills, SessionWorktree? SharedWorktree) options, CancellationToken token)
    {
        if (options.SharedWorktree is not { } shared)
        {
            var isolation = (options.Skills, UseWorktree: false, ScopedLease: true);
            var created = await CreateAsync(profile, token, isolation);
            return created with { LeadWorker = true };
        }

        ProjectStoragePaths.Validate(root, null);
        if (worktrees is null || !await worktrees.VerifyAsync(root, shared, token))
        {
            throw new AgentBackendException("worktree_unavailable", "The lead worktree could not be verified.");
        }

        var backend = BackendFactory.Id(profile.Kind);
        var snapshot = CreateSnapshot(profile.Kind, (false, options.Skills));
        var request = new SessionCreateRequest(shared.Cwd, backend, snapshot) { UseSessionScopedLease = true };
        var metadata = new SessionMetadata(Guid.NewGuid(), DateTimeOffset.UtcNow, request);
        await _files.ImportAsync(metadata, [], token);
        return new SavedSession(metadata.Id, profile, metadata.CreatedAt)
        {
            ScopedLease = true, LeadWorker = true, LeadWorktreeOwner = shared.Id,
            LeadWorktreeBranch = shared.Branch ?? GitWorktrees.Branch(shared.Id)
        };
    }

    internal Task<bool> VerifyLeadWorktreeAsync(SessionMetadata metadata, SavedSession saved, CancellationToken token)
    {
        if (!saved.LeadWorker || saved.LeadWorktreeOwner is not { } owner || saved.LeadWorktreeBranch is not { } branch ||
            worktrees is null)
        {
            return Task.FromResult(false);
        }

        var shared = new SessionWorktree(owner, metadata.WorkingDirectory, branch);
        return worktrees.VerifyAsync(root, shared, token);
    }

    internal async Task<IDisposable> LockLeadAsync(SessionWorktree? worktree, CancellationToken token)
    {
        if (worktree is not { } shared)
        {
            return await LockProjectTurnAsync(token);
        }
        if (worktrees is null || !await worktrees.VerifyAsync(root, shared, token))
        {
            throw new AgentBackendException("worktree_unavailable", "The lead worktree could not be verified.");
        }
        return worktrees.Lock(root, shared.Id);
    }

    private async Task<SavedSession> CreateCoreAsync(BackendProfile profile,
        ((SkillCatalog? Skills, bool UseWorktree, bool ScopedLease) Options, WorktreeStart? Worktree) request,
        CancellationToken token)
    {
        var (options, worktree) = request;
        ProjectStoragePaths.Validate(root, null);
        await ProjectGitIgnore.EnsureAsync(root, worktrees?.Commands, token);
        var backend = BackendFactory.Id(profile.Kind);
        var id = Guid.NewGuid();
        var cwd = worktrees is not null && options.UseWorktree && CanUseWorktree(profile.Kind)
            ? await worktrees.TryCreateAsync(root, (id, worktree), token)
            : null;
        if (options.UseWorktree && cwd is null)
        {
            throw new AgentBackendException("worktree_create_failed", "Git could not create the worktree.");
        }

        var branch = cwd is null ? null : worktree?.Branch ?? GitWorktrees.Branch(id);
        try
        {
            var snapshot = CreateSnapshot(profile.Kind, (cwd is not null, options.Skills));
            var sessionRequest = new SessionCreateRequest(cwd ?? root, backend, snapshot) { UseSessionScopedLease = options.ScopedLease };
            var metadata = new SessionMetadata(id, DateTimeOffset.UtcNow, sessionRequest);
            await _files.ImportAsync(metadata, [], token);
            return new SavedSession(metadata.Id, profile, metadata.CreatedAt) { ScopedLease = options.ScopedLease, WorktreeBranch = branch };
        }
        catch
        {
            if (cwd is not null && worktrees is not null)
            {
                var session = new SessionWorktree(id, cwd, branch);
                await worktrees.TryRollbackAsync(root, session);
            }

            throw;
        }
    }

    internal static bool CanUseWorktree(BackendKind kind) => kind is BackendKind.Claude or BackendKind.Codex;

    internal static bool HasWorktree(SessionMetadata metadata) =>
        metadata.Capabilities.Features.Contains(SessionToolPolicy.WorktreeCapability, StringComparer.Ordinal);

    internal Task<bool> VerifyWorktreeAsync(SessionMetadata metadata, CancellationToken token,
        (Guid Id, string? Branch)? logical = null) =>
        worktrees is not null && HasWorktree(metadata)
            ? worktrees.VerifyAsync(root, new SessionWorktree(logical?.Id ?? metadata.Id, metadata.WorkingDirectory, logical?.Branch), token)
            : Task.FromResult(false);

    internal IDisposable LockWorktree(SessionMetadata metadata, Guid? logicalId = null) =>
        worktrees?.Lock(root, logicalId ?? metadata.Id)
            ?? throw new AgentBackendException("worktree_unavailable", "Worktree management is unavailable.");

    internal Task RemoveWorktreeAsync(SessionMetadata metadata, CancellationToken token, (Guid Id, string? Branch)? logical = null) =>
        worktrees?.RemoveAsync(root, new SessionWorktree(logical?.Id ?? metadata.Id, metadata.WorkingDirectory, logical?.Branch), token)
            ?? throw new AgentBackendException("worktree_unavailable", "Worktree management is unavailable.");

    internal async Task DiscardCreatedAsync(SavedSession saved)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var metadata = await _files.OpenAsync(saved.Id, timeout.Token);
            if (worktrees is not null && HasWorktree(metadata))
            {
                var session = new SessionWorktree(saved.Id, metadata.WorkingDirectory, saved.WorktreeBranch);
                await worktrees.TryRollbackAsync(root, session);
            }

            await DeleteHistoryAsync(saved, () => Task.CompletedTask, timeout.Token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or AgentBackendException or OperationCanceledException)
        {
        }
    }

    private static SessionCapabilitySnapshot CreateSnapshot(BackendKind backend, (bool Worktree, SkillCatalog? Skills) options)
    {
        var tools = new DesktopSessionTools();
        var names = tools.Tools.Select(tool => tool.Name);
        if (options.Skills is { Skills.Count: > 0 })
        {
            names = names.Append(ConfiguredSessionTools.LoadSkill);
        }

        var features = new List<string>();
        if (backend == BackendKind.Codex)
        {
            features.Add(CodexBackend.NativeToolPolicyCapability);
        }

        if (options.Worktree)
        {
            features.Add(SessionToolPolicy.WorktreeCapability);
        }

        var snapshot = new SessionCapabilitySnapshot(names, features);
        return options.Skills?.AddCapabilities(snapshot) ?? snapshot;
    }

    internal const string RetirementMarkerName = "desktop-retired-runtime.quarantine";

    private string RetirementMarker(Guid runtime) =>
        Path.Combine(root, ".parley", "sessions", runtime.ToString("D"), RetirementMarkerName);

    internal static AgentBackendException RetirementBlocked() => new("desktop_retired_runtime_cleanup_failed",
        "The previous agent could not be confirmed stopped. This chat is quarantined; use another chat until that runtime can be recovered safely.");

    private void EnsureNotQuarantined(Guid runtime)
    {
        ProjectStoragePaths.Validate(root, runtime);
        if (ProjectChat.IsRuntimeQuarantined(runtime))
            throw RetirementBlocked();
        // Any entry, even malformed or a symbolic link, is fail-closed.
        try
        {
            _ = File.GetAttributes(RetirementMarker(runtime));
            throw RetirementBlocked();
        }
        catch (FileNotFoundException) { }
    }

    private async Task<IDisposable> LockRetirementAdmissionAsync(Guid runtime, CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, runtime);
        var path = RetirementMarker(runtime) + ".lock";
        try
        {
            _ = RegularPath.Check(path, directory: false);
        }
        catch (FileNotFoundException)
        {
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (locks.TryAcquire(path) is { } handle)
                return handle;
            await Task.Delay(75, token);
        }
    }

    internal async Task<string> MarkRetirementAsync(SessionAccess owner, CancellationToken token = default)
    {
        var runtime = owner.Metadata.Id;
        using var gate = await LockRetirementAdmissionAsync(runtime, token);
        using var admission = await owner.AcquireEffectAdmissionAsync(token, token);
        token.ThrowIfCancellationRequested();
        EnsureNotQuarantined(runtime);
        var marker = Guid.NewGuid().ToString("N");
        await using var stream = new FileStream(RetirementMarker(runtime), FileMode.CreateNew, FileAccess.Write, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(marker), token);
        await stream.FlushAsync(token);
        return marker;
    }

    internal async Task ClearRetirementAsync(SessionAccess owner, string marker)
    {
        var runtime = owner.Metadata.Id;
        using var gate = await LockRetirementAdmissionAsync(runtime, CancellationToken.None);
        using var admission = await owner.AcquireEffectAdmissionAsync(CancellationToken.None, CancellationToken.None);
        ProjectStoragePaths.Validate(root, runtime);
        var path = RetirementMarker(runtime);
        var info = new FileInfo(path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length != marker.Length ||
            !string.Equals(await File.ReadAllTextAsync(path, CancellationToken.None), marker, StringComparison.Ordinal))
            throw RetirementBlocked();

        File.Delete(path);
    }

    internal async Task<SessionAccess> AcquireAsync(SavedSession saved, CancellationToken token)
    {
        EnsureNotQuarantined(saved.ActiveRuntime);
        var metadata = await _files.OpenAsync(saved.ActiveRuntime, token);
        var backend = BackendFactory.Id(saved.Profile.Kind);
        if (metadata.Backend != backend || !MatchesProject(metadata, saved) ||
            metadata.Configuration.UseSessionScopedLease != saved.ScopedLease)
        {
            throw new InvalidDataException("The saved session does not belong to this Desktop project.");
        }

        var project = new ProjectSessionStore(_files, locks);
        var access = await project.AcquireAsync(saved.ActiveRuntime, token);
        try
        {
            EnsureNotQuarantined(saved.ActiveRuntime);
            return access;
        }
        catch
        {
            await access.DisposeAsync();
            throw;
        }
    }

    internal async Task<SessionAccess> TakeoverAsync(SessionLeaseInfo expected, CancellationToken token)
    {
        // Serialize the marker check with its exact-session admission. Both
        // paths acquire this gate before the Core lease/effect gate.
        using var gate = await LockRetirementAdmissionAsync(expected.SessionId, token);
        EnsureNotQuarantined(expected.SessionId);
        var project = new ProjectSessionStore(_files, locks);
        var access = await project.TakeoverAsync(expected, token);
        try
        {
            EnsureNotQuarantined(expected.SessionId);
            return access;
        }
        catch
        {
            await access.DisposeAsync();
            throw;
        }
    }

    internal async Task<SavedSession> CreateRuntimeAsync(SavedSession saved,
        (BackendProfile Profile, SessionMetadata Previous, SkillCatalog Skills, string? Context) target, CancellationToken token)
    {
        EnsureNotQuarantined(saved.ActiveRuntime);
        var id = Guid.NewGuid();
        ProjectStoragePaths.Validate(root, id);
        var snapshot = CreateSnapshot(target.Profile.Kind, (HasWorktree(target.Previous), target.Skills));
        var backend = BackendFactory.Id(target.Profile.Kind);
        var request = new SessionCreateRequest(target.Previous.WorkingDirectory, backend, snapshot) { UseSessionScopedLease = true };
        var metadata = new SessionMetadata(id, DateTimeOffset.UtcNow, request);
        await _files.ImportAsync(metadata, [], token);
        return saved with
        {
            Profile = target.Profile,
            NextProfile = null,
            RuntimeId = id,
            PreviousRuntimes = [.. saved.PreviousRuntimes, saved.ActiveRuntime],
            PendingContext = target.Context,
            ForkBackendSessionId = null,
            ScopedLease = true,
            Mode = saved.Mode == PermissionMode.BypassPermissions ? PermissionMode.Manual : saved.Mode
        };
    }

    internal IAsyncEnumerable<SessionHistoryEntry> ReadArchiveAsync(Guid id, CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, id);
        return _files.ReadHistoryAsync(id, cancellationToken: token);
    }

    internal async Task<SavedSession> CopyHistoryAsync(SavedSession source, SavedSession target, CancellationToken token)
    {
        if (source.DraftWorktree.HasValue)
        {
            return target;
        }

        var targetMetadata = await _files.OpenAsync(target.ActiveRuntime, token);
        var archives = new List<Guid>();
        foreach (var id in source.PreviousRuntimes.Append(source.ActiveRuntime))
        {
            var archive = Guid.NewGuid();
            var metadata = targetMetadata with { Id = archive };
            var records = new List<SessionRecord>();
            var activeLocal = id == source.ActiveRuntime && target.Profile.Kind == BackendKind.OpenAi;
            await foreach (var entry in ReadArchiveAsync(id, token))
            {
                var record = entry.Record;
                if (activeLocal)
                {
                    await _files.AppendAsync(target.ActiveRuntime, record, token);
                    continue;
                }

                if (record.Kind is not ("backend_session_started" or "backend_session_pending" or "approval_requested" or "approval_settled" or "openai_round"))
                {
                    records.Add(record);
                }
            }

            if (activeLocal)
            {
                var targetImages = Images(target.ActiveRuntime);
                await Images(id).CopyToAsync(targetImages, token);
            }
            else if (records.Count != 0)
            {
                await _files.ImportAsync(metadata, records, token);
                var archiveImages = Images(archive);
                await Images(id).CopyToAsync(archiveImages, token);
                archives.Add(archive);
            }
        }

        return target with { PreviousRuntimes = archives };
    }

    internal async Task DeleteHistoryAsync(SavedSession saved, Func<Task> forget, CancellationToken token)
    {
        if (saved.DraftWorktree.HasValue)
        {
            await forget();
            return;
        }

        var ids = saved.PreviousRuntimes.Append(saved.ActiveRuntime).Distinct().ToArray();
        var accesses = new List<SessionAccess>(ids.Length);
        var staged = new List<(string Original, string Removed, bool Directory)>();
        var project = new ProjectSessionStore(_files, locks);
        var completed = false;
        try
        {
            for (var index = 0; index < ids.Length; index++)
            {
                var id = ids[index];
                EnsureNotQuarantined(id);
                var access = await project.AcquireAsync(id, token);
                accesses.Add(access);
                if (!MatchesProject(access.Metadata, saved))
                {
                    throw new InvalidDataException("The saved history does not belong to this project.");
                }

                await access.EnsureWritableAsync(token);
            }

            for (var index = 0; index < ids.Length; index++)
            {
                await accesses[index].EnsureWritableAsync(token);
                EnsureNotQuarantined(ids[index]);
                var folder = Path.Combine(root, ".parley", "sessions", ids[index].ToString("D"));
                StageRemoval(Path.Combine(folder, "meta.json"), staged);
                StageRemoval(Path.Combine(folder, "messages.jsonl"), staged);
                var images = Images(ids[index]);
                StageRemoval(images.DirectoryPath, staged, directory: true);
            }

            await forget();
            completed = true;
        }
        finally
        {
            try
            {
                for (var index = staged.Count - 1; index >= 0; index--)
                {
                    var (original, removed, directory) = staged[index];
                    if (directory)
                    {
                        if (completed)
                        {
                            Directory.Delete(removed, recursive: true);
                        }
                        else
                        {
                            Directory.Move(removed, original);
                        }
                    }
                    else if (completed)
                    {
                        File.Delete(removed);
                    }
                    else
                    {
                        File.Move(removed, original);
                    }
                }
            }
            finally
            {
                for (var index = accesses.Count - 1; index >= 0; index--)
                {
                    await accesses[index].DisposeAsync();
                }
            }
        }
    }

    private static void StageRemoval(string path, List<(string Original, string Removed, bool Directory)> staged, bool directory = false)
    {
        if (directory ? Directory.Exists(path) : File.Exists(path))
        {
            RegularPath.Check(path, directory);
            var removed = path + ".deleting-" + Guid.NewGuid().ToString("N");
            if (directory)
            {
                Directory.Move(path, removed);
            }
            else
            {
                File.Move(path, removed);
            }
            staged.Add((path, removed, directory));
        }
    }

    internal async Task<IDisposable> LockProjectTurnAsync(CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, null);
        var path = Path.Combine(root, ".parley", "desktop-turn.lock");
        try
        {
            _ = RegularPath.Check(path, directory: false);
        }
        catch (FileNotFoundException)
        {
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            var handle = locks.TryAcquire(path);
            if (handle is not null)
            {
                return handle;
            }

            await Task.Delay(75, token);
        }
    }

    private bool MatchesProject(SessionMetadata metadata, SavedSession saved)
    {
        if (!HasWorktree(metadata))
        {
            if (saved.LeadWorker && saved.LeadWorktreeOwner is { } owner && saved.LeadWorktreeBranch is not null)
            {
                var shared = GitWorktrees.WorktreeFolder(root, owner);
                return IsWithinWorktree(metadata.WorkingDirectory, shared);
            }
            return WorkspacePaths.Equal(metadata.WorkingDirectory, root);
        }

        var folder = GitWorktrees.WorktreeFolder(root, saved.Id);
        return IsWithinWorktree(metadata.WorkingDirectory, folder);
    }

    private static bool IsWithinWorktree(string cwd, string folder)
    {
        var relative = Path.GetRelativePath(folder, cwd);
        return WorkspacePaths.Equal(cwd, WorkspacePaths.Normalize(cwd)) &&
            !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
