using System.Net;
using System.Net.Sockets;
using NuGetDesktop;
using Xunit;

public class Performance
{
    [Fact]
    public async Task BudgetExpiryAndCancellation()
    {
        var cache = new ReadCache(2, 10);
        int loads = 0;
        Task<int> Read(string key, int ttl = 60, int cost = 4, CancellationToken token = default) =>
            cache.Read(key, ttl, () => Task.FromResult(++loads), _ => cost, token);
        Assert.Equal(1, await Read("A"));
        Assert.Equal(1, await Read("A"));
        await Read("B");
        await Read("C");
        Assert.Equal(4, await Read("A"));
        await Read("big", cost: 6);
        Assert.Equal(6, await Read("big", cost: 6));
        await Read("expired", 0);
        Assert.Equal(8, await Read("expired"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Read("expired", token: new(true)));
        Assert.Equal(8, loads);
    }

    [Fact]
    public async Task RepeatedRemoteReadsAreScopedToOneCatalog()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        int searches = 0;
        async Task Serve()
        {
            while (!ct.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(ct);
                using var socket = client.GetStream();
                using var reader = new StreamReader(socket);
                var line = await reader.ReadLineAsync(ct);
                while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
                string body;
                if (line!.Contains("/index.json"))
                    body = $$$"""{"version":"3.0.0","resources":[{"@id":"{{{address}}}search","@type":"SearchQueryService/3.0.0-beta"}]}""";
                else
                {
                    Interlocked.Increment(ref searches);
                    await Task.Delay(60, ct);
                    body = """{"totalHits":1,"data":[{"id":"Fixture","version":"1.0.0","description":"Example","authors":["Dev"],"versions":[]}]}""";
                }
                var response = $"HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}";
                await socket.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response), ct);
            }
        }
        var serving = Serve();
        try
        {
            var cache = new ReadCache();
            Catalog Create() => new(new Feed("Fixture", address + "index.json")) { Cache = cache };
            Task<SearchPage> Search(Catalog client) => client.Search("Fixture", false, null, 0, 25, ct);
            var first = Create();
            Assert.Single((await Search(first)).Items);
            Assert.Single((await Search(first)).Items);
            Assert.Equal(1, searches);
            Assert.Single((await Search(Create())).Items);
            Assert.Equal(2, searches);
        }
        finally
        {
            timeout.Cancel();
            try { await serving; } catch (OperationCanceledException) { }
        }
    }
}
