using System.Security.Cryptography;

namespace Parley.Desktop.Files;

internal readonly record struct FileRevision(string? Digest)
{
    internal bool Exists => Digest is not null;

    internal static FileRevision FromBytes(ReadOnlySpan<byte> bytes)
    {
        var digest = SHA256.HashData(bytes);
        return new FileRevision(Convert.ToHexString(digest));
    }
}
