using System.Net;
using System.Runtime.InteropServices;

namespace NuGetDesktop.Markdown;

// Keep DNS, redirects and credentials under the same policy as README images.
// libmpv calls these synchronous callbacks on its demuxer thread.
internal sealed class VideoStream(Uri source, HttpClient? transport = null, string? agent = null) : IDisposable
{
    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectCallback = RemoteImages.Connect, UseCookies = false, UseProxy = false, AllowAutoRedirect = false
    });
    readonly CancellationTokenSource stop = new();
    HttpResponseMessage? response;
    Stream? stream;
    long position, length = -1;
    bool ranges;
    GCHandle root;
    readonly byte[] buffer = new byte[65536];

    async Task OpenAsync(long offset)
    {
        var url = source;
        for (int i = 0; i <= 4 && RemoteImages.Allowed(url); i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (agent != null) request.Headers.UserAgent.ParseAdd(agent);
            request.Headers.Range = new(offset, null);
            var result = await (transport ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false);
            try
            {
                if ((int)result.StatusCode is 301 or 302 or 303 or 307 or 308 && result.Headers.Location is { } location)
                {
                    url = new Uri(url, location);
                    continue;
                }
                var range = result.Content.Headers.ContentRange;
                bool partial = result.StatusCode == HttpStatusCode.PartialContent;
                if (partial ? range?.From != offset : offset != 0 || result.StatusCode != HttpStatusCode.OK)
                    throw new InvalidDataException();
                var body = await result.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                response?.Dispose();
                response = result;
                stream = body;
                ranges = partial;
                length = (partial ? range?.Length : result.Content.Headers.ContentLength) ?? -1;
                position = offset;
                return;
            }
            finally { if (response != result) result.Dispose(); }
        }
        throw new InvalidDataException();
    }

    [DllImport("mpv")] static extern unsafe int mpv_stream_cb_add_ro(nint handle, string protocol, nint cookie,
        delegate* unmanaged<nint,nint,nint*,int> open);

    public unsafe void Register(nint handle, string protocol = "readme")
    {
        root = GCHandle.Alloc(this);
        if (mpv_stream_cb_add_ro(handle, protocol, GCHandle.ToIntPtr(root), &Open) < 0)
            throw new InvalidOperationException();
    }

    static VideoStream From(nint cookie) => (VideoStream)GCHandle.FromIntPtr(cookie).Target!;
    [UnmanagedCallersOnly]
    static unsafe int Open(nint cookie, nint uri, nint* info)
    {
        try
        {
            var self = From(cookie);
            self.OpenAsync(0).GetAwaiter().GetResult();
            info[0] = cookie;
            info[1] = (nint)(delegate* unmanaged<nint,nint,ulong,long>)&Read;
            info[2] = self.ranges ? (nint)(delegate* unmanaged<nint,long,long>)&Seek : 0;
            info[3] = (nint)(delegate* unmanaged<nint,long>)&Size;
            info[4] = (nint)(delegate* unmanaged<nint,void>)&Close;
            info[5] = (nint)(delegate* unmanaged<nint,void>)&Cancel;
            return 0;
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly]
    static long Read(nint cookie, nint destination, ulong count)
    {
        try
        {
            var self = From(cookie);
            var data = self.buffer.AsMemory(0, (int)Math.Min(count, (ulong)self.buffer.Length));
            self.stop.CancelAfter(TimeSpan.FromSeconds(30));
            var read = self.stream!.ReadAsync(data, self.stop.Token);
            var n = read.IsCompletedSuccessfully ? read.Result : read.AsTask().GetAwaiter().GetResult();
            self.stop.CancelAfter(Timeout.Infinite);
            if (n > 0) Marshal.Copy(self.buffer, 0, destination, n);
            self.position += n;
            return n;
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly]
    static long Seek(nint cookie, long offset)
    {
        try
        {
            var self = From(cookie);
            if (offset != self.position) self.OpenAsync(offset).GetAwaiter().GetResult();
            return offset;
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly] static long Size(nint cookie) { try { return From(cookie).length; } catch { return -1; } }
    [UnmanagedCallersOnly] static void Cancel(nint cookie) { try { From(cookie).Stop(); } catch { /* Never unwind into libmpv. */ } }
    [UnmanagedCallersOnly] static void Close(nint cookie) { }
    public void Stop() => stop.Cancel();
    public void Dispose()
    {
        response?.Dispose();
        stop.Dispose();
        if (root.IsAllocated) root.Free();
    }
}
