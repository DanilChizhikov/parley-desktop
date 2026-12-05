using Parley.Core;
using Parley.Core.Codex;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ChatPersistence(string root, ISessionFileLocks locks, GitWorktrees? worktrees = null)
{
    private readonly FileSessionStore _files = new(root, DesktopFileSystem.Instance);

    internal async Task<SavedSession> CreateAsync(BackendProfile profile, CancellationToken token,
        (SkillCatalog? Skills, bool SkipWorktree) options = default)
    {
        ProjectStoragePaths.Validate(root, null);
        await ProjectGitIgnore.EnsureAsync(root, worktrees?.Commands, token);
        var backend = BackendFactory.Id(profile.Kind);
        var id = Guid.NewGuid();
        var cwd = worktrees is not null && !options.SkipWorktree && CanUseWorktree(profile.Kind)
            ? await worktrees.TryCreateAsync(root, id, token)
            : null;

        try
        {
            var snapshot = CreateSnapshot(profile.Kind, (cwd is not null, options.Skills));
            var request = new SessionCreateRequest(cwd ?? root, backend, snapshot);
            var metadata = new SessionMetadata(id, DateTimeOffset.UtcNow, request);
            await _files.ImportAsync(metadata, [], token);
            return new SavedSession(metadata.Id, profile, metadata.CreatedAt);
        }
        catch
        {
            if (cwd is not null && worktrees is not null)
            {
                await worktrees.TryRollbackAsync(root, (id, cwd));
            }

            throw;
        }
    }

    internal static bool CanUseWorktree(BackendKind kind) => kind is BackendKind.Claude or BackendKind.Codex;

    internal static bool HasWorktree(SessionMetadata metadata) =>
        metadata.Capabilities.Features.Contains(SessionToolPolicy.WorktreeCapability, StringComparer.Ordinal);

    internal Task<bool> VerifyWorktreeAsync(SessionMetadata metadata, CancellationToken token) =>
        worktrees is not null && HasWorktree(metadata)
            ? worktrees.VerifyAsync(root, (metadata.Id, metadata.WorkingDirectory), token)
            : Task.FromResult(false);

    internal IDisposable LockWorktree(SessionMetadata metadata) =>
        worktrees?.Lock(root, metadata.Id)
            ?? throw new AgentBackendException("worktree_unavailable", "Worktree management is unavailable.");

    internal Task RemoveWorktreeAsync(SessionMetadata metadata, CancellationToken token) =>
        worktrees?.RemoveAsync(root, (metadata.Id, metadata.WorkingDirectory), token)
            ?? throw new AgentBackendException("worktree_unavailable", "Worktree management is unavailable.");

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

    internal async Task<SessionAccess> AcquireAsync(SavedSession saved, CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, saved.Id);
        var metadata = await _files.OpenAsync(saved.Id, token);
        var backend = BackendFactory.Id(saved.Profile.Kind);
        if (metadata.Backend != backend || !MatchesProject(metadata, saved.Profile.Kind) ||
            metadata.Configuration.UseSessionScopedLease)
        {
            throw new InvalidDataException("The saved session does not belong to this Desktop project.");
        }

        var project = new ProjectSessionStore(_files, locks);
        return await project.AcquireAsync(saved.Id, token);
    }

    internal async Task<SessionAccess> TakeoverAsync(SessionLeaseInfo expected, CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, expected.SessionId);
        var project = new ProjectSessionStore(_files, locks);
        return await project.TakeoverAsync(expected, token);
    }

    private bool MatchesProject(SessionMetadata metadata, BackendKind backend)
    {
        if (!HasWorktree(metadata))
        {
            return WorkspacePaths.Equal(metadata.WorkingDirectory, root);
        }

        var folder = GitWorktrees.WorktreeFolder(root, metadata.Id);
        var cwd = metadata.WorkingDirectory;
        var relative = Path.GetRelativePath(folder, cwd);
        return CanUseWorktree(backend) && WorkspacePaths.Equal(cwd, WorkspacePaths.Normalize(cwd)) &&
            !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
