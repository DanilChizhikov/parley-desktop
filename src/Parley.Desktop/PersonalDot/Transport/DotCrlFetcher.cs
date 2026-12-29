using System.Net;
using System.Net.Sockets;

namespace Parley.Desktop.PersonalDot.Transport;

internal static class DotCrlFetcher
{
    internal const int MaximumCrlBytes = 4 * 1024 * 1024;
    private static readonly HttpClient Client = CreateClient();

    internal static bool TryGetUri(string address, out Uri uri)
    {
        uri = null!;
        if (address.Length > 250 || !Uri.TryCreate(address, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttp ||
            !AllowedHost(parsed.Host) || !parsed.IsDefaultPort || parsed.UserInfo.Length != 0 || parsed.Query.Length != 0 || parsed.Fragment.Length != 0 ||
            !string.Equals(address, parsed.AbsoluteUri, StringComparison.Ordinal) || !parsed.AbsolutePath.EndsWith(".crl", StringComparison.Ordinal))
            return false;
        var path = parsed.AbsolutePath.AsSpan(1, parsed.AbsolutePath.Length - 5);
        if (path.Length == 0 || path[0] == '/' || path[^1] == '/' || parsed.AbsolutePath.Contains("//", StringComparison.Ordinal))
            return false;
        for (var index = 0; index < path.Length; index++)
        {
            var character = path[index];
            if (!char.IsAsciiLetterOrDigit(character) && character is not '/' and not '-' and not '_')
                return false;
        }
        uri = parsed;
        return true;
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] is > 0 and < 224 and not 10 and not 127 &&
               !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127) &&
               !(bytes[0] == 169 && bytes[1] == 254) &&
               !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
               !(bytes[0] == 192 && bytes[1] is 0 or 168) &&
               !(bytes[0] == 198 && bytes[1] is 18 or 19) &&
               !(bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100) &&
               !(bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113) &&
               !(bytes[0] == 192 && bytes[1] == 88 && bytes[2] == 99);
    }

    internal static async Task<byte[]> FetchAsync(Uri uri, CancellationToken token)
    {
        if (!TryGetUri(uri.AbsoluteUri, out _))
            throw new IOException("Unsupported certificate revocation list location.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentEncoding.Count != 0 ||
            response.Content.Headers.ContentLength is > MaximumCrlBytes or <= 0)
            throw new IOException("Certificate revocation list response is unsupported.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var size = await input.ReadAsync(buffer, token).ConfigureAwait(false);
            if (size == 0)
                break;
            if (output.Length + size > MaximumCrlBytes)
                throw new IOException("Certificate revocation list exceeds the size limit.");
            output.Write(buffer, 0, size);
        }
        if (output.Length == 0 || response.Content.Headers.ContentLength is { } length && length != output.Length)
            throw new IOException("Certificate revocation list response is incomplete.");
        return output.ToArray();
    }

    private static bool AllowedHost(string host) => host is "c.pki.goog" or "crl.pki.goog";

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, Credentials = null,
            AutomaticDecompression = DecompressionMethods.None, ConnectCallback = ConnectAsync,
            MaxConnectionsPerServer = 2, PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            ConnectTimeout = TimeSpan.FromSeconds(4), MaxResponseHeadersLength = 16,
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        if (!AllowedHost(context.DnsEndPoint.Host) || context.DnsEndPoint.Port != 80)
            throw new IOException("Unsupported certificate revocation list endpoint.");
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, token).ConfigureAwait(false);
        if (addresses.Length is 0 or > 16 || addresses.Any(address => !IsPublicAddress(address)))
            throw new IOException("Certificate revocation list endpoint did not resolve to public addresses.");
        for (var index = 0; index < addresses.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(addresses[index], 80, token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException)
            {
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new IOException("Public certificate revocation list endpoint is unavailable.");
    }
}
