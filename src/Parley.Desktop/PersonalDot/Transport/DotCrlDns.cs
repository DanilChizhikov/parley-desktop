using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotCrlDns
{
    private const int MaximumMessageBytes = 4096;
    private const int MaximumAnswers = 16;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(2);
    private static readonly IPAddress Resolver = IPAddress.Parse("8.8.8.8");

    internal static bool IsAllowedHost(string host) => host is "c.pki.goog" or "crl.pki.goog";

    internal static Task<IPAddress[]> ResolveAsync(string host, CancellationToken token) =>
        ResolveAsync(host, h => Dns.GetHostAddressesAsync(h, AddressFamily.InterNetwork, token), ResolveFixedAsync, token);

    internal static async Task<IPAddress[]> ResolveAsync(string host, Func<string, Task<IPAddress[]>> system,
        Func<string, CancellationToken, Task<IPAddress[]>> fallback, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsAllowedHost(host))
            throw new IOException("Unsupported certificate revocation list endpoint.");
        IPAddress[] addresses;
        try
        {
            addresses = await system(host).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            token.ThrowIfCancellationRequested();
            addresses = [];
        }
        token.ThrowIfCancellationRequested();
        if (addresses.Length > MaximumAnswers)
            throw new IOException("Certificate revocation list resolution exceeds the answer limit.");
        if (addresses.Any(DotCrlFetcher.IsPublicAddress))
            return RequirePublic(addresses);
        addresses = await fallback(host, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return RequirePublic(addresses);
    }

    private static IPAddress[] RequirePublic(IPAddress[] addresses)
    {
        if (addresses.Length is 0 or > MaximumAnswers || addresses.Any(address => !DotCrlFetcher.IsPublicAddress(address)))
            throw new IOException("Certificate revocation list endpoint did not resolve to public addresses.");
        return addresses;
    }

    internal static byte[] CreateQuery(string host)
    {
        if (!IsAllowedHost(host))
            throw new IOException("Unsupported certificate revocation list endpoint.");
        var query = new byte[12 + host.Length + 2 + 4];
        RandomNumberGenerator.Fill(query.AsSpan(0, 2));
        query[2] = 1;
        query[5] = 1;
        var position = 12;
        foreach (var label in host.Split('.'))
        {
            query[position++] = checked((byte)label.Length);
            foreach (var character in label)
                query[position++] = checked((byte)character);
        }
        position++;
        query[position + 1] = 1;
        query[position + 3] = 1;
        return query;
    }

    internal static IPAddress[] ParseResponse(ReadOnlySpan<byte> response, ReadOnlySpan<byte> query)
    {
        if (query.Length is < 17 or > 64 || response.Length < query.Length || response.Length > MaximumMessageBytes ||
            !response[..2].SequenceEqual(query[..2]))
            throw new IOException("Certificate authority DNS response is invalid.");
        var flags = BinaryPrimitives.ReadUInt16BigEndian(response[2..]);
        var answers = BinaryPrimitives.ReadUInt16BigEndian(response[6..]);
        if ((flags & 0xF84F) != 0x8000 || (flags & 0x0200) != 0 ||
            BinaryPrimitives.ReadUInt16BigEndian(response[4..]) != 1 || answers is 0 or > MaximumAnswers ||
            BinaryPrimitives.ReadUInt16BigEndian(response[8..]) != 0 || BinaryPrimitives.ReadUInt16BigEndian(response[10..]) != 0 ||
            !response.Slice(12, query.Length - 12).SequenceEqual(query[12..]))
            throw new IOException("Certificate authority DNS response is invalid.");
        var addresses = new IPAddress[answers];
        var offset = query.Length;
        var name = query.Slice(12, query.Length - 16);
        for (var index = 0; index < answers; index++)
        {
            if (response.Length - offset < 2)
                throw new IOException("Certificate authority DNS response is truncated.");
            if (response[offset] == 0xC0 && response[offset + 1] == 12)
                offset += 2;
            else if (response.Length - offset >= name.Length && response.Slice(offset, name.Length).SequenceEqual(name))
                offset += name.Length;
            else
                throw new IOException("Certificate authority DNS answer has an unsupported name.");
            if (response.Length - offset < 14 || BinaryPrimitives.ReadUInt16BigEndian(response[offset..]) != 1 ||
                BinaryPrimitives.ReadUInt16BigEndian(response[(offset + 2)..]) != 1 ||
                BinaryPrimitives.ReadUInt16BigEndian(response[(offset + 8)..]) != 4)
                throw new IOException("Certificate authority DNS answer is invalid.");
            addresses[index] = new IPAddress(response.Slice(offset + 10, 4));
            offset += 14;
        }
        if (offset != response.Length)
            throw new IOException("Certificate authority DNS response has trailing data.");
        return RequirePublic(addresses);
    }

    internal static void CheckDeadline(long started, CancellationToken caller, CancellationToken deadline)
    {
        caller.ThrowIfCancellationRequested();
        deadline.ThrowIfCancellationRequested();
        if (Stopwatch.GetElapsedTime(started) >= QueryTimeout)
            throw new TimeoutException("Certificate authority DNS resolution exceeded its deadline.");
    }

    private static async Task<IPAddress[]> ResolveFixedAsync(string host, CancellationToken token)
    {
        var started = Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(QueryTimeout);
        CheckDeadline(started, token, deadline.Token);
        var query = CreateQuery(host);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        CheckDeadline(started, token, deadline.Token);
        await socket.ConnectAsync(Resolver, 53, deadline.Token).ConfigureAwait(false);
        CheckDeadline(started, token, deadline.Token);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        var framed = new byte[query.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(framed, checked((ushort)query.Length));
        query.CopyTo(framed, 2);
        CheckDeadline(started, token, deadline.Token);
        await stream.WriteAsync(framed, deadline.Token).ConfigureAwait(false);
        CheckDeadline(started, token, deadline.Token);
        var prefix = new byte[2];
        await stream.ReadExactlyAsync(prefix, deadline.Token).ConfigureAwait(false);
        CheckDeadline(started, token, deadline.Token);
        var size = BinaryPrimitives.ReadUInt16BigEndian(prefix);
        if (size < query.Length || size > MaximumMessageBytes)
            throw new IOException("Certificate authority DNS response exceeds the message limit.");
        var response = new byte[size];
        CheckDeadline(started, token, deadline.Token);
        await stream.ReadExactlyAsync(response, deadline.Token).ConfigureAwait(false);
        CheckDeadline(started, token, deadline.Token);
        var result = ParseResponse(response, query);
        CheckDeadline(started, token, deadline.Token);
        return result;
    }
}
