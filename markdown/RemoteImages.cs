using System.Net;
using System.Net.Sockets;

namespace NuGetDesktop.Markdown;

public static class RemoteImages
{
    static readonly SemaphoreSlim Slots = new(4);
    static readonly HttpClient Client = new(OperatingSystem.IsBrowser() ? new HttpClientHandler { AllowAutoRedirect = false } : new SocketsHttpHandler
    {
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = Connect
    }) { MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    internal static bool Allowed(Uri uri) => uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && !uri.IsLoopback && uri.HostNameType == UriHostNameType.Dns;

    // Check the actual addresses used to connect, including every redirect.
    internal static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token);
        var candidates = addresses.Where(IsPublic).ToArray();
        if (candidates.Length == 0) throw new HttpRequestException("No public address.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(candidates, context.DnsEndPoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (b.Length == 16)
            return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && (b[1] == 2 ||
                b[1] == 1 && (b[2] < 2 || b[2] == 13 && b[3] == 184)));
        return b[0] is not (0 or 10 or 127 or >= 224)
            && !(b[0] == 100 && b[1] is >= 64 and <= 127)
            && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 172 && b[1] is >= 16 and <= 31)
            && !(b[0] == 192 && b[1] is 0 or 168)
            && !(b[0] == 198 && b[1] is 18 or 19);
    }

    public static async Task<byte[]?> Fetch(Uri uri, CancellationToken token)
    {
        await Slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            for (int i = 0; i <= 3 && Allowed(uri); i++)
            {
                using var response = await Client.GetAsync(uri, timeout.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    return await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)
                    || response.Headers.Location is not { } location) break;
                uri = new Uri(uri, location);
            }
            return null;
        }
        finally { Slots.Release(); }
    }
}
