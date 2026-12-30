using System.Diagnostics;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parley.Desktop.PersonalDot.Transport;

internal sealed class DotRevocationProof(DotValidatedChain chain, DateTimeOffset expires)
{
    private readonly long _started = Stopwatch.GetTimestamp();

    internal string CacheKey => chain.CacheKey;
    internal string IdentityKey => chain.IdentityKey;

    internal bool IsCurrent => DateTimeOffset.UtcNow < expires && Stopwatch.GetElapsedTime(_started) < TimeSpan.FromMinutes(5);

    internal bool Accepts(X509Certificate? certificate, X509Chain? candidate, SslPolicyErrors errors)
    {
        if (!IsCurrent || !chain.Matches(certificate, candidate))
            return false;
        return errors == SslPolicyErrors.None ||
            DotConnectionDiagnostics.IsRevocationUnavailable(errors, candidate?.ChainStatus) &&
            CandidateStatusAllowed(candidate);
    }

    private static bool CandidateStatusAllowed(X509Chain? candidate)
    {
        if (candidate is null || candidate.ChainElements.Count < 2 ||
            candidate.ChainElements[^1].ChainElementStatus.Any(status => status.Status != X509ChainStatusFlags.NoError))
            return false;
        const X509ChainStatusFlags allowed = X509ChainStatusFlags.OfflineRevocation | X509ChainStatusFlags.RevocationStatusUnknown;
        for (var index = 0; index < candidate.ChainElements.Count; index++)
        {
            var element = candidate.ChainElements[index];
            if (element.ChainElementStatus.Any(status => (status.Status & ~allowed) != 0))
                return false;
        }
        return true;
    }
}
