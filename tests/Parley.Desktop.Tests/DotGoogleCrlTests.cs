using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DotGoogleCrlTests
{
    private const string LeafUrl = "http://c.pki.goog/wr2/test.crl";
    private const string IntermediateUrl = "http://c.pki.goog/r/r1.crl";
    private static readonly DateTime Now = DateTime.UtcNow;
    private static readonly AsymmetricCipherKeyPair RootKey = GenerateKey();
    private static readonly AsymmetricCipherKeyPair IntermediateKey = GenerateKey();
    private static readonly AsymmetricCipherKeyPair LeafKey = GenerateKey();
    private static readonly byte[] RootSki = [1, 2, 3, 4];
    private static readonly byte[] IntermediateSki = [5, 6, 7, 8];
    private static readonly X509Name RootName = new("CN=Synthetic Root");
    private static readonly X509Name IntermediateName = new("CN=Synthetic Issuer");
    private static readonly X509Name LeafName = new("CN=smtp.gmail.com");

    [TestMethod]
    public async Task PositiveProofRequiresAllFreshSignedCompleteLists()
    {
        var result = await VerifyAsync(LeafCrl(), IntermediateCrl());
        var expiry = result.Expires;
        Assert.IsFalse(result.Revoked);
        Assert.IsNotNull(expiry);
        Assert.IsTrue(expiry > DateTimeOffset.UtcNow);
        Assert.IsTrue(expiry <= DateTimeOffset.UtcNow.AddMinutes(5));
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(), []));
    }

    [TestMethod]
    public async Task PositiveProofRejectsRevokedLeafAndIntermediate()
    {
        Assert.IsTrue((await VerifyAsync(LeafCrl(revoked: true), IntermediateCrl())).Revoked);
        Assert.IsTrue((await VerifyAsync(LeafCrl(), IntermediateCrl(revoked: true))).Revoked);
    }

    [TestMethod]
    public async Task PositiveProofRejectsStaleFutureAndWrongPartition()
    {
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(stale: true), IntermediateCrl()));
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(future: true), IntermediateCrl()));
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(partition: "http://c.pki.goog/wr2/other.crl"), IntermediateCrl()));
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(partition: null), IntermediateCrl()));
    }

    [TestMethod]
    public async Task PositiveProofRejectsWrongSignatureAndIssuer()
    {
        await Assert.ThrowsExactlyAsync<Org.BouncyCastle.Security.InvalidKeyException>(async () =>
            await VerifyAsync(LeafCrl(wrongKey: true), IntermediateCrl()));
        Assert.AreEqual(default, await VerifyAsync(LeafCrl(wrongIssuer: true), IntermediateCrl()));
        await Assert.ThrowsExactlyAsync<Org.BouncyCastle.Security.InvalidKeyException>(async () =>
            await VerifyAsync(LeafCrl(revoked: true, wrongKey: true), IntermediateCrl()));
    }

    [TestMethod]
    public async Task CallerCancellationIsNotARevocationProof()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () =>
            await DotGoogleCrlValidation.VerifyAsync(Path(), (_, _) => Task.FromResult(LeafCrl()), cancellation.Token));
    }

    [TestMethod]
    public async Task RevocationRemovesPositiveProofAndPreventsConcurrentRepublicationAndAdmission()
    {
        var path = Path();
        using var leaf = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(path[0]);
        using var issuer = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(path[1]);
        using var root = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(path[2]);
        using var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
        chain.ChainPolicy.TrustMode = System.Security.Cryptography.X509Certificates.X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.ExtraStore.Add(issuer);
        chain.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        Assert.IsTrue(chain.Build(leaf));
        var identity = DotValidatedChain.CaptureIdentity("smtp.gmail.com", leaf, chain);
        Assert.IsNotNull(identity);
        var proof = new DotRevocationProof(identity, DateTimeOffset.UtcNow.AddMinutes(1));
        var cache = new DotRevocationCache();
        Assert.IsTrue(cache.Publish(proof));
        Assert.AreSame(proof, cache.Find(identity));
        Assert.IsTrue(cache.Admit(proof, leaf, chain, System.Net.Security.SslPolicyErrors.None));

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Task.Run(async () =>
        {
            ready.SetResult();
            await resume.Task;
            return cache.Publish(proof);
        });
        await ready.Task;
        var signed = await VerifyAsync(LeafCrl(revoked: true), IntermediateCrl());
        Assert.IsTrue(signed.Revoked);
        cache.Revoke(identity.IdentityKey);
        resume.SetResult();
        Assert.IsFalse(await pending);
        Assert.IsNull(cache.Find(identity));
        Assert.IsFalse(cache.IsAllowed(identity.IdentityKey));
        Assert.IsFalse(cache.Admit(proof, leaf, chain, System.Net.Security.SslPolicyErrors.None));
        Assert.IsFalse(cache.Admit(proof, leaf, chain, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors));
        var authCalls = 0;
        Task Invoke() { authCalls++; return Task.CompletedTask; }
        Assert.ThrowsExactly<DotRevocationUnavailableException>(() => cache.StartAuthentication(proof, Invoke, CancellationToken.None));
        Assert.AreEqual(0, authCalls);
        var otherHost = DotValidatedChain.CaptureIdentity("imap.gmail.com", leaf, chain);
        Assert.IsNotNull(otherHost);
        Assert.AreNotEqual(identity.CacheKey, otherHost.CacheKey);
        Assert.AreEqual(identity.IdentityKey, otherHost.IdentityKey);
        Assert.IsFalse(cache.Publish(new DotRevocationProof(otherHost, DateTimeOffset.UtcNow.AddMinutes(1))));
        var separateCache = new DotRevocationCache();
        await separateCache.StartAuthentication(proof, Invoke, CancellationToken.None);
        Assert.AreEqual(1, authCalls);
        var expired = new DotRevocationProof(identity, DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.ThrowsExactly<DotRevocationUnavailableException>(() => separateCache.StartAuthentication(expired, Invoke, CancellationToken.None));
        Assert.AreEqual(1, authCalls);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => separateCache.StartAuthentication(proof, Invoke, cancelled.Token));
        Assert.AreEqual(1, authCalls);
    }

    [TestMethod]
    public void TombstoneOverflowFailsClosedRatherThanForgettingRevocation()
    {
        var cache = new DotRevocationCache();
        cache.Revoke("first");
        Assert.IsTrue(cache.IsAllowed("unrelated"));
        for (var i = 0; i < 100; i++)
            cache.Revoke(i.ToString());
        Assert.IsFalse(cache.IsAllowed("first"));
        Assert.IsFalse(cache.IsAllowed("unrelated"));
    }

    [TestMethod]
    [DataRow("http://c.pki.goog/wr2/75r4ZyA3vA0.crl", true)]
    [DataRow("http://crl.pki.goog/gsr1/gsr1.crl", true)]
    [DataRow("http://127.0.0.1/a.crl", false)]
    [DataRow("http://c.pki.goog.evil.example/a.crl", false)]
    [DataRow("http://c.pki.goog:81/a.crl", false)]
    [DataRow("http://c.pki.goog/a.crl?secret=x", false)]
    [DataRow("http://c.pki.goog/%2e%2e/a.crl", false)]
    [DataRow("http://c.pki.goog/../a.crl", false)]
    [DataRow("http://user@c.pki.goog/a.crl", false)]
    [DataRow("https://c.pki.goog/a.crl", false)]
    public void FetchOnlyAllowsExactPublicGoogleDistributionPoint(string address, bool expected) =>
        Assert.AreEqual(expected, DotCrlFetcher.TryGetUri(address, out _));

    [TestMethod]
    [DataRow("8.8.8.8", true)]
    [DataRow("127.0.0.1", false)]
    [DataRow("10.0.0.1", false)]
    [DataRow("172.16.1.1", false)]
    [DataRow("192.168.1.1", false)]
    [DataRow("169.254.169.254", false)]
    [DataRow("100.64.0.1", false)]
    [DataRow("198.18.0.1", false)]
    [DataRow("::1", false)]
    public void FetchRejectsNonPublicAddresses(string address, bool expected) =>
        Assert.AreEqual(expected, DotCrlFetcher.IsPublicAddress(IPAddress.Parse(address)));

    private static Task<DotCrlValidationResult> VerifyAsync(byte[] leafCrl, byte[] intermediateCrl) =>
        DotGoogleCrlValidation.VerifyAsync(Path(), (uri, _) => Task.FromResult(uri.AbsoluteUri switch
        {
            LeafUrl => leafCrl,
            IntermediateUrl => intermediateCrl,
            _ => Array.Empty<byte>()
        }), CancellationToken.None);

    private static byte[][] Path() =>
    [
        Certificate(1, LeafName, IntermediateName, LeafKey, IntermediateKey, null, IntermediateSki, LeafUrl),
        Certificate(2, IntermediateName, RootName, IntermediateKey, RootKey, IntermediateSki, RootSki, IntermediateUrl),
        Certificate(3, RootName, RootName, RootKey, RootKey, RootSki, RootSki, null)
    ];

    private static byte[] Certificate(int serial, X509Name subject, X509Name issuer, AsymmetricCipherKeyPair key,
        AsymmetricCipherKeyPair signingKey, byte[]? ski, byte[] aki, string? url)
    {
        var generator = new X509V3CertificateGenerator();
        generator.SetSerialNumber(BigInteger.ValueOf(serial));
        generator.SetSubjectDN(subject);
        generator.SetIssuerDN(issuer);
        generator.SetNotBefore(Now.AddDays(-1));
        generator.SetNotAfter(Now.AddDays(1));
        generator.SetPublicKey(key.Public);
        generator.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(ski is not null));
        generator.AddExtension(X509Extensions.KeyUsage, true, new KeyUsage(ski is null ? KeyUsage.DigitalSignature : KeyUsage.KeyCertSign | KeyUsage.CrlSign));
        generator.AddExtension(X509Extensions.AuthorityKeyIdentifier, false, new AuthorityKeyIdentifier(aki));
        if (ski is not null)
            generator.AddExtension(X509Extensions.SubjectKeyIdentifier, false, new SubjectKeyIdentifier(ski));
        if (url is not null)
            generator.AddExtension(X509Extensions.CrlDistributionPoints, false, new CrlDistPoint(new[] { new DistributionPoint(Point(url), null, null) }));
        return generator.Generate(new Asn1SignatureFactory("SHA256WITHRSA", signingKey.Private)).GetEncoded();
    }

    private static byte[] LeafCrl(bool revoked = false, bool stale = false, bool future = false, string? partition = LeafUrl,
        bool wrongKey = false, bool wrongIssuer = false) =>
        Crl(wrongIssuer ? RootName : IntermediateName, IntermediateSki, wrongKey ? LeafKey : IntermediateKey,
            partition, revoked ? 1 : 0, stale ? Now.AddMinutes(-10) : future ? Now.AddMinutes(1) : Now.AddMinutes(-1),
            stale ? Now.AddMinutes(-1) : Now.AddHours(1));

    private static byte[] IntermediateCrl(bool revoked = false) =>
        Crl(RootName, RootSki, RootKey, null, revoked ? 2 : 0, Now.AddMinutes(-1), Now.AddHours(1));

    private static byte[] Crl(X509Name issuer, byte[] ski, AsymmetricCipherKeyPair key, string? partition, int revoked,
        DateTime thisUpdate, DateTime nextUpdate)
    {
        var generator = new X509V2CrlGenerator();
        generator.SetIssuerDN(issuer);
        generator.SetThisUpdate(thisUpdate);
        generator.SetNextUpdate(nextUpdate);
        generator.AddExtension(X509Extensions.AuthorityKeyIdentifier, false, new AuthorityKeyIdentifier(ski));
        generator.AddExtension(X509Extensions.CrlNumber, false, new CrlNumber(BigInteger.One));
        if (partition is not null)
            generator.AddExtension(X509Extensions.IssuingDistributionPoint, true, new IssuingDistributionPoint(Point(partition), true, false, null, false, false));
        if (revoked != 0)
            generator.AddCrlEntry(BigInteger.ValueOf(revoked), Now.AddMinutes(-2), 1);
        return generator.Generate(new Asn1SignatureFactory("SHA256WITHRSA", key.Private)).GetEncoded();
    }

    private static DistributionPointName Point(string url) => new(DistributionPointName.FullName,
        new GeneralNames(new GeneralName(GeneralName.UniformResourceIdentifier, url)));

    private static AsymmetricCipherKeyPair GenerateKey()
    {
        var generator = new RsaKeyPairGenerator();
        generator.Init(new KeyGenerationParameters(new SecureRandom(), 2048));
        return generator.GenerateKeyPair();
    }
}
