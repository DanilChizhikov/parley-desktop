using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot.Transport;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DotCrlDnsTests
{
    private const string Host = "c.pki.goog";
    private static readonly IPAddress Public = IPAddress.Parse("142.250.9.94");
    private static readonly IPAddress Reserved = IPAddress.Parse("240.0.1.20");

    [TestMethod]
    public void ExactDirectAAnswersSupportQuestionCompressionAndFullName()
    {
        var query = DotCrlDns.CreateQuery(Host);
        var response = Response(query, [Public, IPAddress.Parse("8.8.4.4")]);
        CollectionAssert.AreEqual(new[] { Public, IPAddress.Parse("8.8.4.4") }, DotCrlDns.ParseResponse(response, query));
        CollectionAssert.AreEqual(new[] { Public }, DotCrlDns.ParseResponse(Response(query, [Public], false), query));
    }

    [TestMethod]
    public void RejectsMalformedOrMismatchedDnsReplies()
    {
        var query = DotCrlDns.CreateQuery(Host);
        var response = Response(query, [Public]);
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse(response[..^1], query));
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse([.. response, 0], query));
        RejectMutation(response, query, 0, 1);
        RejectMutation(response, query, 2, 0x80);
        RejectMutation(response, query, 2, 0x08);
        RejectMutation(response, query, 2, 0x02);
        RejectMutation(response, query, 3, 0x01);
        RejectMutation(response, query, 3, 0x40);
        RejectMutation(response, query, 5, 0x01);
        RejectMutation(response, query, 9, 0x01);
        RejectMutation(response, query, 11, 0x01);
        RejectMutation(response, query, 13, 0x01);
        RejectMutation(response, query, query.Length + 1, 0x01);
        RejectMutation(response, query, query.Length + 3, 0x04);
        RejectMutation(response, query, query.Length + 5, 0x01);
        RejectMutation(response, query, query.Length + 11, 0x01);
    }

    [TestMethod]
    public void RejectsMixedReservedOrPrivateAddresses()
    {
        var query = DotCrlDns.CreateQuery(Host);
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse(Response(query, [Public, Reserved]), query));
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse(Response(query, [IPAddress.Loopback]), query));
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse(Response(query, [Reserved]), query));
    }

    [TestMethod]
    public async Task PublicSystemResolutionDoesNotContactFallback()
    {
        var fallbackCalls = 0;
        var result = await DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(new[] { Public }), (_, _) =>
        {
            fallbackCalls++;
            return Task.FromResult(new[] { Public });
        }, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { Public }, result);
        Assert.AreEqual(0, fallbackCalls);
    }

    [TestMethod]
    public async Task ReservedSystemResolutionUsesOnlyPublicFallbackAndMixedAnswersFailClosed()
    {
        var fallbackCalls = 0;
        Task<IPAddress[]> Fallback(string host, CancellationToken token)
        {
            Assert.AreEqual(Host, host);
            token.ThrowIfCancellationRequested();
            fallbackCalls++;
            return Task.FromResult(new[] { Public });
        }
        CollectionAssert.AreEqual(new[] { Public }, await DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(new[] { Reserved }), Fallback, CancellationToken.None));
        CollectionAssert.AreEqual(new[] { Public }, await DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(Array.Empty<IPAddress>()), Fallback, CancellationToken.None));
        await Assert.ThrowsExactlyAsync<IOException>(() => DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(new[] { Public, Reserved }), Fallback, CancellationToken.None));
        await Assert.ThrowsExactlyAsync<IOException>(() => DotCrlDns.ResolveAsync("other.example", _ => throw new AssertFailedException("System resolver called."), Fallback, CancellationToken.None));
        await Assert.ThrowsExactlyAsync<IOException>(() => DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(new[] { Reserved }), (_, _) => Task.FromResult(new[] { Reserved }), CancellationToken.None));
        Assert.AreEqual(2, fallbackCalls);
    }

    [TestMethod]
    public async Task CancellationNeverStartsOrAdmitsFallback()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => DotCrlDns.ResolveAsync(Host, _ => throw new AssertFailedException("System resolution started."), (_, _) => throw new AssertFailedException("Fallback started."), cancellation.Token));
        using var during = new CancellationTokenSource();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => DotCrlDns.ResolveAsync(Host, _ => Task.FromResult(new[] { Reserved }), (_, _) =>
        {
            during.Cancel();
            return Task.FromResult(new[] { Public });
        }, during.Token));
    }

    [TestMethod]
    public void FinalAdmissionRejectsMonotonicExpiryEvenBeforeTimerCancellation()
    {
        var start = Stopwatch.GetTimestamp();
        DotCrlDns.CheckDeadline(start, CancellationToken.None, CancellationToken.None);
        var late = start - 3 * Stopwatch.Frequency;
        Assert.ThrowsExactly<TimeoutException>(() => DotCrlDns.CheckDeadline(late, CancellationToken.None, CancellationToken.None));
        using var deadline = new CancellationTokenSource();
        deadline.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => DotCrlDns.CheckDeadline(start, CancellationToken.None, deadline.Token));
    }

    private static byte[] Response(byte[] query, IPAddress[] addresses, bool compressed = true)
    {
        using var output = new MemoryStream();
        var header = query.ToArray();
        header[2] = 0x81;
        header[3] = 0x80;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), checked((ushort)addresses.Length));
        output.Write(header);
        foreach (var address in addresses)
        {
            if (compressed)
                output.Write([0xC0, 12]);
            else
                output.Write(query.AsSpan(12, query.Length - 16));
            output.Write([0, 1, 0, 1, 0, 0, 0, 30, 0, 4]);
            output.Write(address.GetAddressBytes());
        }
        return output.ToArray();
    }

    private static void RejectMutation(byte[] response, byte[] query, int offset, byte mask)
    {
        var changed = response.ToArray();
        changed[offset] ^= mask;
        Assert.ThrowsExactly<IOException>(() => DotCrlDns.ParseResponse(changed, query));
    }
}
