using System.Net;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NuGetDesktop;

/// <summary>What GitLab returns on sign-in: the access token, the refresh token and when the first one expires.</summary>
public sealed record OAuthSession(string Access, string Renewal, DateTimeOffset Expires)
{
    /// <summary>It expires within two minutes or sooner: it is renewed before use.</summary>
    public bool AboutToExpire(DateTimeOffset now) => Expires - now < TimeSpan.FromMinutes(2);
}

/// <summary>
/// GitLab sign-in with OAuth: authorization code with PKCE (S256) and redirect to http://127.0.0.1:{port}/callback,
/// where the app listens. GitLab requires the (non-confidential) application to be registered with that exact address;
/// the client id is kept per server in the settings.
/// </summary>
public static class GitLabOAuth
{
    public const string Scopes = "api";

    // Deploy public client IDs alongside the executable. Never share an ID across origins.
    internal static Dictionary<string, string> SharedClients(string directory)
    {
        var clients = new Dictionary<string, string>();
        var path = Path.Combine(directory, "gitlab-oauth.json");
        try
        {
            if (!File.Exists(path)) return clients;
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            if (json.RootElement.ValueKind != JsonValueKind.Object) return clients;
            foreach (var item in json.RootElement.EnumerateObject())
            {
                if (!Uri.TryCreate(item.Name, UriKind.Absolute, out var origin) ||
                    origin.Scheme != "https" || origin.UserInfo.Length != 0 ||
                    origin.AbsolutePath != "/" || origin.Query + origin.Fragment != "" ||
                    item.Value.ValueKind != JsonValueKind.String) continue;
                var id = item.Value.GetString()?.Trim();
                if (!string.IsNullOrEmpty(id)) clients[origin.AbsoluteUri] = id;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Manual registration remains available if deployment settings are unavailable.
        }
        return clients;
    }

    public static string Redirect(int port) => $"http://127.0.0.1:{port}/callback/";

    /// <summary>A random 43-character verifier and its S256 challenge, both in base64url without padding.</summary>
    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string AuthorizationAddress(Uri server, string client, int port, string state, string challenge) =>
        new Uri(server, "/oauth/authorize") + "?" + Query(
            ("client_id", client), ("redirect_uri", Redirect(port)), ("response_type", "code"),
            ("state", state), ("scope", Scopes), ("code_challenge", challenge), ("code_challenge_method", "S256"));

    private static string Query(params (string Key, string Value)[] pairs) =>
        string.Join("&", pairs.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

    /// <summary>
    /// Opens the browser on GitLab's authorization page, waits for the redirect on the local port and exchanges the code
    /// for the tokens. <paramref name="open"/> receives the address to open.
    /// </summary>
    public static async Task<OAuthSession> SignIn(Uri server, string client, int port, Action<string> open, CancellationToken cancel)
    {
        var (verifier, challenge) = Pkce();
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        using var listener = new HttpListener();
        listener.Prefixes.Add(Redirect(port));
        try { listener.Start(); }
        catch (HttpListenerException) { throw new InvalidOperationException("Could not start the GitLab callback listener."); }
        open(AuthorizationAddress(server, client, port, state, challenge));
        string? code = null;
        while (code == null)
        {
            var fetch = listener.GetContextAsync();
            var ready = await Task.WhenAny(fetch, Task.Delay(Timeout.Infinite, cancel));
            if (ready != fetch) throw new OperationCanceledException(cancel);
            var ctx = await fetch;
            var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url?.Query ?? "");
            if (q["state"] != state) { Respond(ctx, "Unexpected sign-in response."); continue; }
            if (string.IsNullOrEmpty(q["code"])) { Respond(ctx, "Sign-in cancelled."); throw new InvalidOperationException("GitLab authorization declined."); }
            code = q["code"];
            Respond(ctx, "Authorization received. Return to NuGet Desktop.");
        }
        return await Request(server, ("grant_type", "authorization_code"), ("client_id", client), ("code", code),
            ("redirect_uri", Redirect(port)), ("code_verifier", verifier));
    }

    /// <summary>A new access token from the refresh token (GitLab gives a new refresh token too).</summary>
    public static Task<OAuthSession> Renew(Uri server, string client, int port, string renewal) =>
        Request(server, ("grant_type", "refresh_token"), ("client_id", client), ("refresh_token", renewal), ("redirect_uri", Redirect(port)));

    private static void Respond(HttpListenerContext ctx, string text)
    {
        var html = $"<!doctype html><html lang=\"en\"><meta charset=utf-8><title>NuGet Desktop</title><body style=\"font:15px system-ui;margin:48px\"><p>{WebUtility.HtmlEncode(text)}</p>";
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes);
        ctx.Response.Close();
    }

    internal sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? Access,
        [property: JsonPropertyName("refresh_token")] string? Renewal,
        [property: JsonPropertyName("expires_in")] int? Seconds,
        [property: JsonPropertyName("created_at")] long? Created);

    private static async Task<OAuthSession> Request(Uri server, params (string, string)[] fields)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        using var body = new FormUrlEncodedContent(fields.Select(c => new KeyValuePair<string, string>(c.Item1, c.Item2)));
        using var r = await http.PostAsync(new Uri(server, "/oauth/token"), body);
        var text = await r.Content.ReadAsStringAsync();
        r.EnsureSuccessStatusCode();
        var t = JsonSerializer.Deserialize(text, AppJson.Default.TokenResponse);
        if (t?.Access is not { Length: > 0 } access) throw new InvalidOperationException("GitLab did not return an access token.");
        var from = t.Created is { } c ? DateTimeOffset.FromUnixTimeSeconds(c) : DateTimeOffset.UtcNow;
        // with no expiry stated, GitLab's: two hours
        return new OAuthSession(access, t.Renewal ?? "", from.AddSeconds(t.Seconds ?? 7200));
    }
}
