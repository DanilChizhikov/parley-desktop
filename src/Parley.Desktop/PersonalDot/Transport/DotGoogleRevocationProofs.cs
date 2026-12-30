using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotGoogleRevocationProofs
{
    private static readonly DotRevocationCache Cache = new();

    internal static void ObservePlatformRevocation(string host, X509Certificate? certificate, X509Chain? chain)
    {
        if (chain is null || !DotValidatedChain.SupportsHost(host) ||
            !chain.ChainStatus.Any(status => (status.Status & X509ChainStatusFlags.Revoked) != 0) &&
            !chain.ChainElements.Cast<X509ChainElement>().Any(element => element.ChainElementStatus.Any(status => (status.Status & X509ChainStatusFlags.Revoked) != 0)))
            return;
        if (DotValidatedChain.CaptureIdentity(host, certificate, chain) is { } identity)
            Cache.Revoke(identity.IdentityKey);
    }

    internal static bool Admit(DotRevocationProof proof, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors) =>
        Cache.Admit(proof, certificate, chain, errors);

    internal static bool IsAllowed(DotRevocationProof proof) => proof.IsCurrent && Cache.IsAllowed(proof.IdentityKey);

    internal static Task StartAuthentication(DotRevocationProof proof, Func<Task> invoke, CancellationToken token) =>
        Cache.StartAuthentication(proof, invoke, token);

    internal static async Task<DotRevocationProof?> GetAsync(DotValidatedChain chain, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Cache.IsAllowed(chain.IdentityKey) || !chain.VerifyPlatformPath())
            return null;
        if (Cache.Find(chain) is { } existing)
            return existing;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var result = await DotGoogleCrlValidation.VerifyAsync(chain.Certificates, DotCrlFetcher.FetchAsync, deadline.Token).ConfigureAwait(false);
        if (result.Revoked)
        {
            Cache.Revoke(chain.IdentityKey);
            token.ThrowIfCancellationRequested();
            return null;
        }
        token.ThrowIfCancellationRequested();
        if (result.Expires is not { } expiry || !chain.VerifyPlatformPath())
            return null;
        var proof = new DotRevocationProof(chain, expiry);
        return Cache.Publish(proof) ? proof : null;
    }
}
