using System.Security.Cryptography;
using System.Text;
using Parley.Desktop.Infrastructure;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Workspace;

// Persistent lock files are intentionally never removed: all windows and processes
// must acquire the same inode before using or editing a project's membership.
internal sealed class ProjectMembershipLocks(string directory)
{
    private const int MaximumRuntimeEntries = 10000;
    private readonly OperatingSystemSessionFileLocks _locks = new();
    private readonly string _directory = Path.Combine(directory, "project-membership-locks");

    internal IDisposable AcquireUse(string root) => _locks.TryAcquireShared(LockPath(root)) ?? throw Busy();

    internal IDisposable AcquireChanges(WorkspaceState before, WorkspaceState after)
    {
        var roots = before.Projects.Select(project => project.Root).Concat(after.Projects.Select(project => project.Root))
            .Distinct(WorkspacePaths.Comparer);
        var acquired = new List<IDisposable>();
        try
        {
            foreach (var root in roots)
            {
                var old = before.Find(root);
                var next = after.Find(root);
                if (old?.IsMultiFolder != true && next?.IsMultiFolder != true ||
                    old is not null && next is not null && old.Folders.SequenceEqual(next.Folders))
                    continue;
                // WorkspaceStore already holds workspace.lock. Never wait for a
                // live use lease while holding the workspace gate: provider work
                // may need to persist its own workspace state before completing.
                acquired.Add(_locks.TryAcquire(LockPath(root)) ?? throw Busy());
                RequireRetirementClear(root, old, next);
            }
            return new Lease(acquired);
        }
        catch
        {
            Release(acquired);
            throw;
        }
    }

    private static void RequireRetirementClear(string root, WorkspaceProject? before, WorkspaceProject? after)
    {
        var runtimes = (before?.Sessions ?? []).Concat(after?.Sessions ?? [])
            .SelectMany(session => session.PreviousRuntimes.Append(session.ActiveRuntime)).Distinct().ToArray();
        if (runtimes.Any(ProjectChat.IsRuntimeQuarantined))
            throw RetirementBusy();

        // Under exclusive membership admission, an in-process native discard
        // cannot create another marker: it owns the shared membership lease
        // until retirement cleanup is proven. A marker survives process loss.
        // Inspect only this project's own direct runtime directories; an orphan
        // marker must not disappear merely because workspace metadata changed.
        root = WorkspacePaths.Normalize(root);
        try { _ = RegularPath.Check(root, true); }
        catch (Exception error) when (runtimes.Length == 0 && error is (FileNotFoundException or DirectoryNotFoundException))
        {
            return;
        }

        ProjectStoragePaths.Validate(root, null);
        var sessions = Path.Combine(root, ".parley", "sessions");
        try { _ = RegularPath.Check(sessions, true); }
        catch (FileNotFoundException) when (runtimes.Length == 0) { return; }
        catch (DirectoryNotFoundException) when (runtimes.Length == 0) { return; }

        var entries = 0;
        foreach (var entry in Directory.EnumerateFileSystemEntries(sessions))
        {
            if (++entries > MaximumRuntimeEntries)
                throw RetirementBusy();
            if (!Guid.TryParseExact(Path.GetFileName(entry), "D", out _))
                continue;
            _ = RegularPath.Check(entry, true);
            try
            {
                _ = File.GetAttributes(Path.Combine(entry, ChatPersistence.RetirementMarkerName));
                throw RetirementBusy();
            }
            catch (FileNotFoundException) { }
        }
    }

    private static IOException RetirementBusy() => new("A project agent is quarantined. Its runtime must be recovered before changing project folders.");

    private string LockPath(string root)
    {
        var normalized = WorkspacePaths.Normalize(root);
        if (OperatingSystem.IsWindows()) normalized = normalized.ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        Directory.CreateDirectory(_directory);
        var directoryPath = RegularPath.Check(_directory, true);
        var path = Path.Combine(directoryPath, key + ".lock");
        try { RegularPath.Check(path, false); }
        catch (FileNotFoundException) { }
        return path;
    }

    private static IOException Busy() => new("Stop active work in all windows before changing project folders.");

    private static void Release(IReadOnlyList<IDisposable> leases)
    {
        for (var index = leases.Count - 1; index >= 0; index--) leases[index].Dispose();
    }

    private sealed class Lease(IReadOnlyList<IDisposable> leases) : IDisposable
    {
        private IReadOnlyList<IDisposable>? _leases = leases;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _leases, null) is { } held) Release(held);
        }
    }
}
