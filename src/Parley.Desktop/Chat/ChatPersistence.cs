using Parley.Core;
using Parley.Core.Codex;
using Parley.Core.Skills;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Workspace;

namespace Parley.Desktop.Chat;

internal sealed class ChatPersistence(string root, ISessionFileLocks locks)
{
    private readonly FileSessionStore _files = new(root, DesktopFileSystem.Instance);

    internal async Task<SavedSession> CreateAsync(BackendProfile profile, CancellationToken token, SkillCatalog? skills = null)
    {
        ProjectStoragePaths.Validate(root, null);
        await ProjectGitIgnore.EnsureAsync(root, token);
        var tools = new DesktopSessionTools();
        var names = tools.Tools.Select(tool => tool.Name);
        if (skills is { Skills.Count: > 0 })
        {
            names = names.Append(ConfiguredSessionTools.LoadSkill);
        }
        string[] features = profile.Kind == BackendKind.Codex ? [CodexBackend.NativeToolPolicyCapability] : [];
        var snapshot = new SessionCapabilitySnapshot(names, features);
        if (skills is not null)
        {
            snapshot = skills.AddCapabilities(snapshot);
        }
        var backend = BackendFactory.Id(profile.Kind);
        var request = new SessionCreateRequest(root, backend, snapshot);
        var metadata = await _files.CreateAsync(request, token);
        return new SavedSession(metadata.Id, profile, metadata.CreatedAt);
    }

    internal async Task<SessionAccess> AcquireAsync(SavedSession saved, CancellationToken token)
    {
        ProjectStoragePaths.Validate(root, saved.Id);
        var metadata = await _files.OpenAsync(saved.Id, token);
        var backend = BackendFactory.Id(saved.Profile.Kind);
        if (metadata.Backend != backend || !WorkspacePaths.Equal(metadata.WorkingDirectory, root) ||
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
}
