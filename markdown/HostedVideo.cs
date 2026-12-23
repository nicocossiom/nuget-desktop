using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NuGetDesktop.Markdown;

internal record VideoSource(int Height, Uri Url, string Format, Uri? Audio = null, string? Agent = null);

internal record VideoInfo(string? Title, string? Channel, Uri? Thumbnail)
{
    internal static VideoInfo From(JsonElement data)
    {
        string? Value(string key) => data.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
        Uri.TryCreate(Value("thumbnail_url"), UriKind.Absolute, out var thumbnail);
        return new(Value("title"), Value("author_name") ?? Value("channel") ?? Value("uploader"),
            thumbnail is { Host: "i.ytimg.com" } && RemoteImages.Allowed(thumbnail) ? thumbnail : null);
    }
}

internal static partial class HostedVideo
{
    [GeneratedRegex(@"[?&]v=[\w-]{11}(&|$)")]
    private static partial Regex YouTubeWatchQueryRegex();

    [GeneratedRegex(@"^/(shorts|embed)/[\w-]{11}/?$")]
    private static partial Regex YouTubeShortOrEmbedRegex();

    [GeneratedRegex(@"^/[\w-]{11}/?$")]
    private static partial Regex YouTuBePathRegex();

    [GeneratedRegex(@"^/(video/)?[0-9]+/?$")]
    private static partial Regex VimeoPathRegex();

    [GeneratedRegex(@"[?&]v=([\w-]{11})")]
    private static partial Regex YouTubeIdExtractRegex();
    const string Version = "2026.12.12";
    const string Hash = "4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6";
    static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NuGetDesktop", "Video", Version, "yt-dlp.exe");

    static string? Installed => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(Path.IsPathFullyQualified).Select(dir => Path.Combine(dir, OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp"))
        .FirstOrDefault(File.Exists);
    public static bool NeedsInstall => OperatingSystem.IsWindows() && !File.Exists(Cache) && Installed == null;

    public static string? Provider(Uri url)
    {
        if (!RemoteImages.Allowed(url)) return null;
        return url.Host switch
        {
            "www.youtube.com" or "youtube.com" or "m.youtube.com" when
                url.AbsolutePath == "/watch" && YouTubeWatchQueryRegex().IsMatch(url.Query) ||
                YouTubeShortOrEmbedRegex().IsMatch(url.AbsolutePath) => "YouTube",
            "youtu.be" when YouTuBePathRegex().IsMatch(url.AbsolutePath) => "YouTube",
            "vimeo.com" or "www.vimeo.com" or "player.vimeo.com" when VimeoPathRegex().IsMatch(url.AbsolutePath) => "Vimeo",
            _ => null
        };
    }

    static async Task Verify(string path, CancellationToken token)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexString(await SHA256.HashDataAsync(file, token)) != Hash) throw new InvalidDataException();
    }

    public static async Task Install(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Cache)!);
        string temp = Cache + Guid.NewGuid().ToString("N");
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseCookies = false });
            using var data = await client.GetStreamAsync($"https://github.com/yt-dlp/yt-dlp/releases/download/{Version}/yt-dlp.exe", token);
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await data.CopyToAsync(file, token);
            await Verify(temp, token);
            if (!File.Exists(Cache)) File.Move(temp, Cache);
        }
        finally { File.Delete(temp); }
    }

    internal static async Task<VideoInfo?> Preview(Uri url, Func<Uri, CancellationToken, Task<byte[]?>> fetch, CancellationToken token)
    {
        // Only send the public video ID, never a tracking query or playlist.
        var id = url.AbsolutePath == "/watch"
            ? YouTubeIdExtractRegex().Match(url.Query).Groups[1].Value
            : url.AbsolutePath.TrimEnd('/').Split('/')[^1];
        var watch = Uri.EscapeDataString("https://www.youtube.com/watch?v=" + id);
        var bytes = await fetch(new Uri($"https://www.youtube.com/oembed?url={watch}&format=json"), token);
        if (bytes is not { Length: > 0 and < 65536 }) return null;
        using var data = JsonDocument.Parse(bytes);
        return VideoInfo.From(data.RootElement);
    }

    public static async Task<(VideoSource[] Sources, VideoInfo Info)> Resolve(Uri url, CancellationToken token)
    {
        if (Provider(url) == null) throw new InvalidDataException();
        var exe = Installed ?? Cache;
        if (exe == Cache) await Verify(exe, token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var process = new Process { StartInfo = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-cache-dir",
                "--js-runtimes", "node", "--socket-timeout", "10", "--retries", "1",
                "--dump-single-json", "--skip-download", "--", url.AbsoluteUri }
        }};
        process.Start();
        using var registration = timeout.Token.Register(() =>
        {
            try { process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        var json = await process.StandardOutput.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        await errors;
        if (process.ExitCode != 0) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(json);
        return (Parse(doc), VideoInfo.From(doc.RootElement));
    }

    static VideoSource[] Parse(JsonDocument doc)
    {
        static string? Text(JsonElement item, string key) =>
            item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static Uri? Address(JsonElement item) =>
            Uri.TryCreate(Text(item, "url"), UriKind.Absolute, out var uri) && RemoteImages.Allowed(uri) ? uri : null;
        var formats = doc.RootElement.GetProperty("formats").EnumerateArray()
            .Where(f => Text(f, "protocol") == "https" && Address(f) != null &&
                (!f.TryGetProperty("has_drm", out var drm) || drm.ValueKind != JsonValueKind.True)).ToArray();
        var audio = formats.LastOrDefault(f => Text(f,"format_id") == "140");
        if (audio.ValueKind == JsonValueKind.Undefined)
            audio = formats.LastOrDefault(f => Text(f,"ext") == "m4a" && Text(f,"vcodec") == "none");
        Uri? track = audio.ValueKind == JsonValueKind.Undefined ? null : Address(audio);
        var results = new List<VideoSource>();
        foreach (var f in formats)
        {
            if (Text(f,"ext") is not ("mp4" or "webm") || Text(f,"vcodec") == "none" ||
                !f.TryGetProperty("height", out var h) || h.ValueKind != JsonValueKind.Number ||
                !h.TryGetInt32(out int height) || height is <= 0 or > 1080) continue;
            bool separate = Text(f,"acodec") == "none";
            if (separate && (track == null || Text(f,"ext") != "mp4")) continue;
            var agent = f.TryGetProperty("http_headers", out var headers) && headers.ValueKind == JsonValueKind.Object
                ? Text(headers, "User-Agent") : null;
            results.Add(new(height, Address(f)!, Text(f,"ext") == "mp4" ? "mov" : "matroska", separate ? track : null, agent));
        }
        return results.OrderByDescending(x => x.Height).ThenBy(x => x.Audio != null).DistinctBy(x => x.Height).ToArray();
    }
}
