namespace Parley.Desktop.Chat.UnityDiagnostics;

internal sealed class UnityCliVerification(UnityCliIdentity identity, FileStream file) : IDisposable
{
    internal UnityCliIdentity Identity { get; } = identity;

    internal bool IsCurrent()
    {
        try
        {
            if (UnityCliFileIdentity.Read(file) != Identity.Stamp)
            {
                return false;
            }

            using var current = UnityDiagnosticPaths.OpenExecutable(Identity.Path);
            return UnityCliFileIdentity.Read(current) == Identity.Stamp;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public void Dispose() => file.Dispose();
}
