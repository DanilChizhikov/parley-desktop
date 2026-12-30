using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Pkix;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.X509;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotGoogleCrlValidation
{
    private const int MaximumTotalBytes = 16 * 1024 * 1024;

    internal static async Task<DotCrlValidationResult> VerifyAsync(IReadOnlyList<byte[]> path,
        Func<Uri, CancellationToken, Task<byte[]>> fetch, CancellationToken token)
    {
        if (path.Count is < 2 or > DotValidatedChain.MaximumCertificates)
            return default;
        var parser = new X509CertificateParser();
        var certificates = new X509Certificate[path.Count];
        var now = DateTime.UtcNow;
        var expires = now.AddMinutes(5);
        for (var index = 0; index < certificates.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var encoded = path[index];
            if (encoded.Length is 0 or > 32 * 1024)
                return default;
            var certificate = parser.ReadCertificate(encoded);
            if (certificate is null || !certificate.GetEncoded().AsSpan().SequenceEqual(encoded) || !StrongKey(certificate) ||
                certificate.NotBefore > now || certificate.NotAfter <= now ||
                (index < certificates.Length - 1 && !StrongSignature(certificate.SigAlgOid)))
                return default;
            certificates[index] = certificate;
            if (expires > certificate.NotAfter)
                expires = certificate.NotAfter;
        }

        var lists = new List<X509Crl>();
        var total = 0;
        for (var index = 0; index < certificates.Length - 1; index++)
        {
            token.ThrowIfCancellationRequested();
            var certificate = certificates[index];
            var issuer = certificates[index + 1];
            var uri = DistributionUri(certificate);
            if (uri is null)
                return default;
            var bytes = await fetch(uri, token).ConfigureAwait(false);
            if (bytes.Length is 0 or > DotCrlFetcher.MaximumCrlBytes || (total += bytes.Length) > MaximumTotalBytes)
                return default;
            var crl = new X509CrlParser().ReadCrl(bytes);
            if (crl is null || !crl.GetEncoded().AsSpan().SequenceEqual(bytes) || !ValidScope(crl, certificate, issuer) ||
                crl.ThisUpdate > now || crl.NextUpdate is not { } next || next <= now)
                return default;
            crl.Verify(new Asn1VerifierFactoryProvider(issuer.GetPublicKey()));
            if (next <= DateTime.UtcNow)
                return default;
            if (crl.IsRevoked(certificate))
                return new DotCrlValidationResult(null, true);
            if (expires > next)
                expires = next;
            lists.Add(crl);
        }

        token.ThrowIfCancellationRequested();
        var anchor = new TrustAnchor(certificates[^1], null);
        var parameters = new PkixParameters(new HashSet<TrustAnchor> { anchor })
        {
            IsRevocationEnabled = true,
            IsUseDeltasEnabled = false,
        };
        parameters.SetAdditionalLocationsEnabled(false);
        parameters.AddStoreCrl(CollectionUtilities.CreateStore(lists));
        parameters.AddStoreCert(CollectionUtilities.CreateStore(certificates));
        var certPath = new PkixCertPath(certificates[..^1]);
        new PkixCertPathValidator().Validate(certPath, parameters);
        token.ThrowIfCancellationRequested();
        return expires > DateTime.UtcNow ? new DotCrlValidationResult(new DateTimeOffset(expires.ToUniversalTime()), false) : default;
    }

    private static Uri? DistributionUri(X509Certificate certificate)
    {
        if (certificate.GetExtensionValue(X509Extensions.FreshestCrl) is not null ||
            certificate.GetExtensionValue(X509Extensions.CrlDistributionPoints) is not { } extension)
            return null;
        var points = CrlDistPoint.GetInstance(Asn1Object.FromByteArray(extension.GetOctets())).GetDistributionPoints();
        if (points.Length != 1 || points[0].CrlIssuer is not null || points[0].Reasons is not null)
            return null;
        return PointUri(points[0].DistributionPointName);
    }

    private static Uri? PointUri(DistributionPointName? point)
    {
        if (point is null || point.Type != DistributionPointName.FullName)
            return null;
        var names = GeneralNames.GetInstance(point.Name).GetNames();
        if (names.Length != 1 || names[0].TagNo != GeneralName.UniformResourceIdentifier)
            return null;
        var address = DerIA5String.GetInstance(names[0].Name).GetString();
        return DotCrlFetcher.TryGetUri(address, out var uri) ? uri : null;
    }

    private static bool ValidScope(X509Crl crl, X509Certificate certificate, X509Certificate issuer)
    {
        if (crl.Version != 2 || !StrongSignature(crl.SigAlgOid) ||
            !crl.IssuerDN.GetEncoded().AsSpan().SequenceEqual(issuer.SubjectDN.GetEncoded()) ||
            !certificate.IssuerDN.GetEncoded().AsSpan().SequenceEqual(issuer.SubjectDN.GetEncoded()) ||
            issuer.GetKeyUsage() is not { Length: >= 7 } usage || !usage[6] ||
            crl.GetExtensionValue(X509Extensions.DeltaCrlIndicator) is not null || crl.GetExtensionValue(X509Extensions.FreshestCrl) is not null ||
            crl.GetExtensionValue(X509Extensions.AuthorityKeyIdentifier) is not { } authority ||
            issuer.GetExtensionValue(X509Extensions.SubjectKeyIdentifier) is not { } subject)
            return false;
        var aki = AuthorityKeyIdentifier.GetInstance(Asn1Object.FromByteArray(authority.GetOctets()));
        var ski = SubjectKeyIdentifier.GetInstance(Asn1Object.FromByteArray(subject.GetOctets()));
        if (aki.AuthorityCertIssuer is not null || aki.AuthorityCertSerialNumber is not null ||
            aki.KeyIdentifier is not { } key || !key.GetOctets().AsSpan().SequenceEqual(ski.GetKeyIdentifier()))
            return false;
        var critical = crl.GetCriticalExtensionOids();
        if (critical is not null && critical.Any(oid => oid.ToString() != X509Extensions.IssuingDistributionPoint.Id))
            return false;
        var uri = DistributionUri(certificate);
        if (uri is null)
            return false;
        var ca = certificate.GetBasicConstraints() >= 0;
        if (crl.GetExtensionValue(X509Extensions.IssuingDistributionPoint) is not { } idpExtension)
            return ca;
        if (critical is null || !critical.Any(oid => oid.ToString() == X509Extensions.IssuingDistributionPoint.Id))
            return false;
        var idp = IssuingDistributionPoint.GetInstance(Asn1Object.FromByteArray(idpExtension.GetOctets()));
        if (idp.IsIndirectCrl || idp.OnlyContainsAttributeCerts || idp.OnlySomeReasons is not null ||
            (idp.OnlyContainsCACerts && !ca) || (idp.OnlyContainsUserCerts && ca))
            return false;
        var issuing = PointUri(idp.DistributionPoint);
        return issuing is not null && string.Equals(uri.AbsoluteUri, issuing.AbsoluteUri, StringComparison.Ordinal);
    }

    private static bool StrongSignature(string oid) => oid is "1.2.840.113549.1.1.11" or "1.2.840.113549.1.1.12" or
        "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.2" or "1.2.840.10045.4.3.3" or "1.2.840.10045.4.3.4";

    private static bool StrongKey(X509Certificate certificate) => certificate.GetPublicKey() switch
    {
        RsaKeyParameters rsa => rsa.Modulus.BitLength >= 2048,
        ECPublicKeyParameters ec => ec.Parameters.Curve.FieldSize >= 256,
        _ => false
    };
}
