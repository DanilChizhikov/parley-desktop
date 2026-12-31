using System.Security.Cryptography;
using System.Text;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

// Persistent lock files are intentionally never removed: all windows and processes
// must acquire the same inode before using or editing a project's membership.
internal sealed class ProjectMembershipLocks(string directory)
{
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
            }
            return new Lease(acquired);
        }
        catch
        {
            Release(acquired);
            throw;
        }
    }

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
