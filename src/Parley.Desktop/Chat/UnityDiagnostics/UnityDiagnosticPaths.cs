using System.Security.Cryptography;
using Parley.Desktop.Infrastructure;

namespace Parley.Desktop.Chat.UnityDiagnostics;

internal static class UnityDiagnosticPaths
{
    private const long MaximumExecutableBytes = 256 * 1024 * 1024;

    internal static string? ProjectRoot(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path))
            {
                return null;
            }

            var segments = path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            if (Array.Exists(segments, segment => segment is "." or ".."))
            {
                return null;
            }

            var root = RegularPath.Check(path, directory: true);
            var assets = Path.Combine(root, "Assets");
            var packages = Path.Combine(root, "Packages");
            var settings = Path.Combine(root, "ProjectSettings", "ProjectVersion.txt");
            RegularPath.Check(assets, directory: true);
            RegularPath.Check(packages, directory: true);
            RegularPath.Check(settings, directory: false);
            return root;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static string InstalledCliPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var executable = OperatingSystem.IsWindows() ? "unity.exe" : "unity";
        return Path.Combine(home, ".unity", "bin", executable);
    }

    internal static FileStream OpenExecutable(string path)
    {
        var canonical = RegularPath.Check(path, directory: false);
        return OperatingSystem.IsWindows()
            ? new FileStream(canonical, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan)
            : RegularFileRead.Open(canonical);
    }

    internal static async Task<UnityCliIdentity?> IdentifyCliAsync(string path, CancellationToken token)
    {
        using var verified = await VerifyCliAsync(path, token);
        return verified?.Identity;
    }

    internal static async Task<UnityCliVerification?> VerifyCliAsync(string path, CancellationToken token)
    {
        FileStream? file = null;
        try
        {
            var canonical = RegularPath.Check(path, directory: false);
            file = OpenExecutable(canonical);
            var stamp = UnityCliFileIdentity.Read(file);
            if (stamp.Length is <= 0 or > MaximumExecutableBytes)
            {
                return null;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[65536];
            long read = 0;
            int count;
            while ((count = await file.ReadAsync(buffer, token)) != 0)
            {
                read += count;
                if (read > stamp.Length)
                {
                    return null;
                }

                hash.AppendData(buffer, 0, count);
            }

            token.ThrowIfCancellationRequested();
            var digest = Convert.ToHexString(hash.GetHashAndReset());
            var identity = new UnityCliIdentity(canonical, digest, stamp);
            var verified = new UnityCliVerification(identity, file);
            if (read != stamp.Length || !verified.IsCurrent())
            {
                return null;
            }

            file = null;
            return verified;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        finally
        {
            file?.Dispose();
        }
    }
}
