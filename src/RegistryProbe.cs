#if STARTUP_PROBE
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.IO.Compression;
using NuGet.Packaging.Core;
using NuGet.Versioning;

namespace NuGetDesktop;

// Loopback fixture only. No account or real registry is used.
internal static class RegistryProbe
{
    internal static async Task Run(string result)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var ct = timeout.Token;
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            var origin = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            using (var writer = new StreamWriter(zip.CreateEntry("Demo.nuspec").Open()))
                writer.Write("<package><metadata><id>Demo</id><version>1.0.0</version><authors>Test</authors><description>Fixture</description></metadata></package>");
            var bytes = buffer.ToArray();
            var auth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("test:fixture"));
            async Task Serve()
            {
                while (!ct.IsCancellationRequested)
                {
                    using var socket = await server.AcceptTcpClientAsync(ct);
                    using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream, Encoding.Latin1);
                    var line = await reader.ReadLineAsync(ct);
                    int length = 0;
                    bool authorized = false;
                    while (await reader.ReadLineAsync(ct) is { Length: > 0 } h)
                    {
                        if (h == "Authorization: " + auth) authorized = true;
                        if (h.StartsWith("Content-Length: ")) length = int.Parse(h[16..]);
                    }
                    var status = "200 OK";
                    var body = Array.Empty<byte>();
                    if (line == "GET /index.json HTTP/1.1")
                        body = Encoding.UTF8.GetBytes($$$"""{"version":"3.0.0","resources":[{"@id":"{{{origin}}}/flat/","@type":"PackageBaseAddress/3.0.0"}]}""");
                    else if (!authorized) status = "401 Unauthorized";
                    else if (line == "GET /flat/demo/index.json HTTP/1.1") body = """{"versions":["1.0"]}"""u8.ToArray();
                    else if (line == "GET /flat/demo/1.0.0/demo.1.0.0.nupkg HTTP/1.1") body = bytes;
                    else if (line == "PUT /upload HTTP/1.1")
                    {
                        var content = new char[length];
                        if (await reader.ReadBlockAsync(content.AsMemory(), ct) != length) throw new EndOfStreamException();
                        if (Encoding.Latin1.GetBytes(content).AsSpan().IndexOf(bytes.AsSpan()) < 0) status = "400 Bad Request";
                    }
                    else status = "404 Not Found";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n"), ct);
                    await stream.WriteAsync(body, ct);
                }
            }
            var serving = Serve();
            var feed = new Feed("Demo", origin + "/index.json");
            var catalog = new Catalog(feed, new SessionLogin("test", "fixture"));
            var id = new PackageIdentity("Demo", NuGetVersion.Parse("1.0.0"));
            var archive = await catalog.Download(id, ct);
            if (!await catalog.Exists(id, ct) || await catalog.Exists(new PackageIdentity("Demo", NuGetVersion.Parse("2.0.0")), ct))
                throw new InvalidDataException("Incorrect existence check");
            try { await catalog.CheckDestination(archive, ct); throw new Exception("Duplicate accepted"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("already exists")) { }
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            await catalog.Upload(http, archive, origin + "/upload", "", ct);
            timeout.Cancel();
            try { await serving; } catch (OperationCanceledException) { }
            File.WriteAllText(result, "PASS authenticated download, duplicate detection and multipart upload");
        }
        catch (Exception ex) { File.WriteAllText(result, ex.ToString()); Environment.ExitCode = 1; }
    }
}
#endif
