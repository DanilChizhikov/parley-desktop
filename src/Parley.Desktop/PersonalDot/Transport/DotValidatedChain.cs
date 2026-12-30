using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Parley.Desktop.PersonalDot.Transport;

internal sealed class DotValidatedChain
{
    internal const int MaximumCertificates = 6;
    private const int MaximumCertificateBytes = 32 * 1024;
    private readonly byte[][] _certificates;

    internal string Host { get; }
    internal string CacheKey { get; }
    internal string IdentityKey { get; }
    internal IReadOnlyList<byte[]> Certificates => _certificates;

    private DotValidatedChain(string host, byte[][] certificates)
    {
        Host = host;
        _certificates = certificates;
        var parts = certificates.Select(bytes => Convert.ToHexString(SHA256.HashData(bytes)));
        IdentityKey = string.Join(':', parts);
        CacheKey = host + ":" + IdentityKey;
    }

    internal static bool SupportsHost(string host) => host.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("imap.gmail.com", StringComparison.OrdinalIgnoreCase);

    internal static DotValidatedChain? Capture(string host, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (!SupportsHost(host) || certificate is null || chain is null ||
            !DotConnectionDiagnostics.IsRevocationUnavailable(errors, chain.ChainStatus) ||
            chain.ChainElements.Count is < 2 or > MaximumCertificates)
            return null;

        var root = chain.ChainElements[^1];
        if (root.ChainElementStatus.Any(status => status.Status != X509ChainStatusFlags.NoError))
            return null;

        var now = DateTime.UtcNow;
        const X509ChainStatusFlags permitted = X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;
        foreach (var element in chain.ChainElements)
        {
            if (element.ChainElementStatus.Any(status => (status.Status & ~permitted) != 0) ||
                element.Certificate.NotBefore.ToUniversalTime() > now || element.Certificate.NotAfter.ToUniversalTime() <= now)
                return null;
        }
        return CaptureIdentity(host, certificate, chain);
    }

    internal static DotValidatedChain? CaptureIdentity(string host, X509Certificate? certificate, X509Chain? chain)
    {
        if (!SupportsHost(host) || certificate is null || chain is null ||
            chain.ChainElements.Count is < 2 or > MaximumCertificates)
            return null;
        var entries = new byte[chain.ChainElements.Count][];
        for (var index = 0; index < entries.Length; index++)
        {
            var bytes = chain.ChainElements[index].Certificate.RawData;
            if (bytes.Length is 0 or > MaximumCertificateBytes)
                return null;
            entries[index] = bytes;
        }
        if (!certificate.GetRawCertData().AsSpan().SequenceEqual(entries[0]))
            return null;
        return new DotValidatedChain(host.ToLowerInvariant(), entries);
    }

    internal bool Matches(X509Certificate? certificate, X509Chain? chain)
    {
        if (certificate is null || chain is null || chain.ChainElements.Count != _certificates.Length ||
            !certificate.GetRawCertData().AsSpan().SequenceEqual(_certificates[0]))
            return false;
        for (var index = 0; index < _certificates.Length; index++)
        {
            if (!chain.ChainElements[index].Certificate.RawDataMemory.Span.SequenceEqual(_certificates[index]))
                return false;
        }
        return true;
    }

    internal bool VerifyPlatformPath()
    {
        var certificates = new X509Certificate2[_certificates.Length];
        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
            for (var index = 0; index < certificates.Length; index++)
            {
                certificates[index] = X509CertificateLoader.LoadCertificate(_certificates[index]);
                if (index > 0)
                    chain.ChainPolicy.ExtraStore.Add(certificates[index]);
            }
            return chain.Build(certificates[0]) && Matches(certificates[0], chain) &&
                chain.ChainStatus.All(status => status.Status == X509ChainStatusFlags.NoError);
        }
        finally
        {
            for (var index = 0; index < certificates.Length; index++)
                certificates[index]?.Dispose();
        }
    }
}
