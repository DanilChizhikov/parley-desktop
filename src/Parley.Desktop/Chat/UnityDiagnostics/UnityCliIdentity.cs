namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed record UnityCliIdentity(string Path, string Sha256, long Length, long LastWriteTicks);
