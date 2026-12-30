using System.Security.Cryptography;
using System.Text;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Workspace;

/// <summary>Opt-in macOS live-mail test profile, requiring a stable private directory owned by the current user.</summary>
internal sealed class LiveTestProfile : IDisposable
{
    internal const string Argument = "--test-profile";
    internal const string MarkerName = ".parley-live-test-profile";
    internal const string MarkerPrefix = "parley-live-test-v1:";
    private const string LockName = ".parley-live-test.lock";
    private const int MaxEntries = 10000;
    private const int MaxDepth = 24;
    private static readonly string[] WorkspaceEntries = ["workspace.json", "workspace.lock", "personal-dot.json", "personal-dot.lock", "personal-dot-operation.lock"];
    private readonly MacProfileEntry _root;
    private readonly MacProfileEntry _marker;
    private readonly MacProfileEntry _lock;
    private readonly Guid _id;
    private readonly string _boundary;

    internal string DirectoryPath { get; }
    internal string GlobalDirectory => Path.Combine(DirectoryPath, ".parley");
    internal string CredentialPrefix { get; }

    private LiveTestProfile(string directory, string boundary, Guid id, MacProfileEntry root, MacProfileEntry marker, MacProfileEntry lease)
    {
        DirectoryPath = directory;
        _boundary = boundary;
        _id = id;
        _root = root;
        _marker = marker;
        _lock = lease;
        var identity = SHA256.HashData(Encoding.UTF8.GetBytes($"{id:N}\n{directory}"));
        CredentialPrefix = "live-test:" + Convert.ToHexString(identity).ToLowerInvariant() + ":";
    }

    internal static string? ReadArgument(string[] arguments)
    {
        if (arguments.Any(value => value.StartsWith(Argument + "=", StringComparison.Ordinal)))
            throw new ArgumentException("Use --test-profile followed by one absolute directory.");
        var index = Array.IndexOf(arguments, Argument);
        if (index < 0)
            return null;
        if (arguments.Count(value => value == Argument) != 1 || index + 1 >= arguments.Length ||
            arguments.Contains("--preview", StringComparer.Ordinal) || !Path.IsPathFullyQualified(arguments[index + 1]))
            throw new ArgumentException("The live test profile requires one absolute directory and cannot be combined with preview.");
        return arguments[index + 1];
    }

    internal static LiveTestProfile Open(string directory)
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("An isolated live test profile is supported on macOS only.");
        if (!Path.IsPathFullyQualified(directory))
            throw new ArgumentException("A live test profile requires an absolute directory.", nameof(directory));
        var normalized = WorkspacePaths.Normalize(RegularPath.Check(directory, directory: true));
        var temp = WorkspacePaths.Normalize(Path.GetTempPath());
        var boundary = Below(normalized, "/private/tmp") ? "/private/tmp" : temp;
        if (!Below(normalized, boundary))
            throw new IOException("The live test profile must be inside an isolated temporary directory.");
        RequirePrivateAncestors(normalized, boundary);
        var root = MacProfileEntry.Owned(normalized, directory: true, exactMode: 0x1c0);
        MacProfileEntry? marker = null;
        MacProfileEntry? lease = null;
        try
        {
            marker = MacProfileEntry.Owned(Path.Combine(normalized, MarkerName), directory: false, exactMode: 0x180);
            var id = ReadMarker(marker);
            lease = MacProfileEntry.AcquireLock(Path.Combine(normalized, LockName));
            ValidateTree(normalized);
            var profile = new LiveTestProfile(normalized, boundary, id, root, marker, lease);
            profile.RequireSame();
            return profile;
        }
        catch
        {
            lease?.Dispose();
            marker?.Dispose();
            root.Dispose();
            throw;
        }
    }

    internal void RequireSame()
    {
        RequirePrivateAncestors(DirectoryPath, _boundary);
        _root.RequireSame();
        _marker.RequireSame();
        _lock.RequireSame();
        if (ReadMarker(_marker) != _id)
            throw new IOException("The live test profile marker changed.");
        for (var index = 0; index < WorkspaceEntries.Length; index++)
        {
            VerifyIfPresent(WorkspaceEntries[index], directory: false);
        }
        VerifyIfPresent(".parley", directory: true);
        VerifyIfPresent("personal-dot-relay-v1", directory: true);
        VerifyIfPresent("logs", directory: true);
        VerifyIfPresent("codex", directory: true);
    }

    internal void RequireDefaultCodexTree()
    {
        RequireSame();
        var path = Path.Combine(DirectoryPath, "codex");
        if (MacProfileEntry.Exists(path))
            ValidateTree(path);
    }

    private void VerifyIfPresent(string name, bool directory)
    {
        var path = Path.Combine(DirectoryPath, name);
        if (MacProfileEntry.Exists(path))
        {
            using var verified = MacProfileEntry.Owned(path, directory);
        }
    }

    public void Dispose()
    {
        _lock.Dispose();
        _marker.Dispose();
        _root.Dispose();
    }

    private static Guid ReadMarker(MacProfileEntry marker)
    {
        var length = MarkerPrefix.Length + 32 + 1;
        if (RandomAccess.GetLength(marker.Handle) != length)
            throw new IOException("The live test profile marker is invalid.");
        var bytes = new byte[length];
        var read = 0;
        while (read < length)
        {
            var count = RandomAccess.Read(marker.Handle, bytes.AsSpan(read), read);
            if (count == 0)
                throw new IOException("The live test profile marker is invalid.");
            read += count;
        }
        if (RandomAccess.GetLength(marker.Handle) != length)
            throw new IOException("The live test profile marker is invalid.");
        var text = Encoding.ASCII.GetString(bytes);
        if (!text.StartsWith(MarkerPrefix, StringComparison.Ordinal) || !text.EndsWith('\n') ||
            !Guid.TryParseExact(text.AsSpan(MarkerPrefix.Length, 32), "N", out var id) || id == Guid.Empty)
            throw new IOException("The live test profile marker is invalid.");
        return id;
    }

    private static void ValidateTree(string root)
    {
        var pending = new Stack<(string Directory, int Depth)>();
        pending.Push((root, 0));
        var count = 0;
        while (pending.TryPop(out var directory))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory.Directory))
            {
                if (++count > MaxEntries)
                    throw new IOException("The live test profile is too large to validate.");
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("The live test profile contains a link.");
                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                using var verified = MacProfileEntry.Owned(entry, isDirectory);
                if (!isDirectory)
                    continue;
                if (directory.Depth == MaxDepth)
                    throw new IOException("The live test profile is too deep to validate.");
                pending.Push((entry, directory.Depth + 1));
            }
        }
    }

    private static void RequirePrivateAncestors(string root, string boundary)
    {
        RegularPath.Check(root, directory: true);
        using var trustedBoundary = boundary == "/private/tmp"
            ? MacProfileEntry.StickyTemporaryDirectory(boundary) : MacProfileEntry.Owned(boundary, directory: true);
        for (var path = root; !string.Equals(path, boundary, StringComparison.Ordinal); path = Path.GetDirectoryName(path)!)
        {
            using var verified = MacProfileEntry.Owned(path, directory: true);
        }
    }

    private static bool Below(string path, string parent) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
