using NuGet.Configuration;
using System.Text.Json;

namespace NuGetDesktop;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<FeedAuth>))]
public enum FeedAuth { Automatic, Anonymous, Config, Basic, Token, GitLab }

public record Feed(string Name, string Address, bool Enabled = true)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool GitLabGroup => !Local && Uri.TryCreate(Address, UriKind.Absolute, out var url)
        && url.AbsolutePath.Contains("/api/v4/groups/", StringComparison.OrdinalIgnoreCase);
    public bool? RememberLogin { get; init; }
    public FeedAuth Authentication { get; init; }
    public bool Local => Path.IsPathFullyQualified(Address);
    public override string ToString() => Name;

    public static Feed Create(string name, string address, bool enabled = true)
    {
        name = name.Trim();
        address = address.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a source name.");
        if (Path.IsPathFullyQualified(address)) address = Path.GetFullPath(address);
        else if (!Uri.TryCreate(address, UriKind.Absolute, out var url) ||
                 url.Scheme != "https" || url.UserInfo + url.Query + url.Fragment != "")
            throw new ArgumentException("Use an HTTPS index without credentials, query or fragment, or an absolute folder path.");
        return new(name, address, enabled);
    }
}

public record Bookmark(string Address, string Id, string Version);

public sealed class Preferences
{
    public Dictionary<string, string> CustomAccents { get; set; } = [];
    public Dictionary<string, string> OAuthClients { get; set; } = [];
    public List<string> RememberedGitLab { get; set; } = [];
    public int PageSize { get; set; } = 25;
    public bool Paginated { get; set; }
    public bool DiskCache { get; set; } = true;
    public bool CacheOtherFeeds { get; set; } = true;
    public bool LoadRemoteImages { get; set; } = true;
    public bool GroupSources { get; set; } = true;
    public bool LocalCollapsed { get; set; }
    public bool RemoteCollapsed { get; set; }
    public string Accent { get; set; } = "theme";
    public bool AccentLogo { get; set; }
    public bool AccentSelection { get; set; } = true;
    public string Theme { get; set; } = Themes.System;
    public List<Feed> Sources { get; set; } = [];
    public List<string> Hidden { get; set; } = [];
    public List<Bookmark> Favorites { get; set; } = [];
    public List<Bookmark> Recent { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string FileName { get; set; } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NuGetDesktop", "preferences.json");

    // Runtime only. A matching display name must never authorize a different endpoint.
    readonly Dictionary<string, PackageSourceCredential> configured = new(StringComparer.Ordinal);

    internal void Import(PackageSource item)
    {
        var feed = Feed.Create(item.Name, item.Source, item.IsEnabled);
        if (!feed.Local && item.Credentials is { } credentials)
            configured.TryAdd(feed.Address, credentials);
        if (!Hidden.Contains(feed.Address) && !Sources.Any(s => s.Address == feed.Address))
            Sources.Add(feed);
    }

    internal PackageSourceCredential? CredentialsFor(Feed feed) => configured.GetValueOrDefault(feed.Address);

    public Catalog OpenCatalog(Feed feed, SessionLogin? login = null)
    {
        if (feed.Local || feed.Authentication == FeedAuth.Anonymous) return new(feed);
        var config = CredentialsFor(feed);
        return feed.Authentication switch
        {
            FeedAuth.Automatic => new(feed, login, config),
            FeedAuth.Config => new(feed, null, config ?? throw new InvalidOperationException("No NuGet.Config credentials match this URL. Edit the source to choose another method.")),
            FeedAuth.Basic or FeedAuth.Token or FeedAuth.GitLab => new(feed, login ?? throw new InvalidOperationException("Sign in again using Edit source.")),
            _ => throw new InvalidOperationException("Unknown authentication method.")
        };
    }

    public static Preferences Load(out string warning, string? path = null)
    {
        warning = "";
        var state = new Preferences();
        var isolated = path != null;
        path ??= state.FileName;
        try
        {
            if (File.Exists(path)) state = JsonSerializer.Deserialize(File.ReadAllText(path), AppJson.Default.Preferences) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            warning = "Could not read preferences. Using configured NuGet sources.";
        }
        try
        {
            state.FileName = path;
            if (isolated) return state;
            var settings = Settings.LoadDefaultSettings(Directory.GetCurrentDirectory());
            foreach (var item in new PackageSourceProvider(settings).LoadPackageSources())
            {
                try { state.Import(item); }
                catch (ArgumentException) { warning = "Skipped unsupported NuGet sources. Use HTTPS or a local folder."; }
            }
        }
        catch { warning = "Could not read NuGet configuration. Check your NuGet.Config."; }
        return state;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var temp = FileName + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(this, AppJson.Default.Preferences));
        File.Move(temp, FileName, true);
    }
}

public sealed class SessionLogin(string user, string password)
{
    public string User { get; } = user;
    public string Password { get; } = password;
}
