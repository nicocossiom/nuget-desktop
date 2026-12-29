using NuGet.Configuration;
using System.Text.Json;

namespace NuGetDesktop;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<FeedAuth>))]
public enum FeedAuth { Automatic, Anonymous, Config, Basic, Token, GitLab, GitHub }

public record Feed(string Name, string Address, bool Enabled = true)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool GitLabGroup => !Local && Uri.TryCreate(Address, UriKind.Absolute, out var url)
        && url.AbsolutePath.Contains("/api/v4/groups/", StringComparison.OrdinalIgnoreCase);
    public string? GitHubUser { get; init; }
    public bool? RememberLogin { get; init; }
    public FeedAuth Authentication { get; init; }
    public bool Local => Path.IsPathFullyQualified(Address);
    public override string ToString() => Name;

    public static Feed Create(string name, string address, bool enabled = true)
    {
        name = name.Trim();
        address = address.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a source name.");
        if (OperatingSystem.IsBrowser() && Path.IsPathFullyQualified(address))
            throw new ArgumentException("Browser feeds require an HTTPS NuGet v3 service index.");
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
    public Dictionary<string, DateTimeOffset> Visits { get; set; } = [];
    public List<string> Publications { get; set; } = [];
    public double WindowWidth { get; set; } = 1160;
    public double WindowHeight { get; set; } = 780;
    public int? WindowX { get; set; }
    public int WindowY { get; set; }
    public double SidebarWidth { get; set; } = 226;
    public bool UseBrowserTabs { get; set; }
    public bool HideSidebar { get; set; }
    public Dictionary<string,string> FeedSymbols { get; set; } = [];
    public Dictionary<string,string> FeedTints { get; set; } = [];
    public Dictionary<string, string> CustomAccents { get; set; } = [];
    public Dictionary<string, string> OAuthClients { get; set; } = [];
#if BROWSER
    [System.Text.Json.Serialization.JsonIgnore]
#endif
    public List<GitHubProfile> RememberedGitHub { get; set; } = [];
#if BROWSER
    [System.Text.Json.Serialization.JsonIgnore]
#endif
    public List<string> RememberedGitLab { get; set; } = [];
    public int PageSize { get; set; } = 25;
    public bool Paginated { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public string Language { get; set; } = "en";
    public bool DiskCache { get; set; } = true;
    public bool CacheOtherFeeds { get; set; } = true;
    public string? PreferredGpu { get; set; }
    public bool HardwareAcceleration { get; set; } = OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();
    public bool LoadRemoteImages { get; set; } = true;
    public bool GroupSources { get; set; } = true;
    public bool LocalCollapsed { get; set; }
    public bool RemoteCollapsed { get; set; }
    public string Accent { get; set; } = "theme";
    public bool AccentLogo { get; set; }
    public bool AccentSelection { get; set; } = true;
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public string Theme { get; set; } = Themes.System;
    public List<Feed> Sources { get; set; } = [];
    public List<string> Hidden { get; set; } = [];
    public List<Bookmark> Favorites { get; set; } = [];
    public List<Bookmark> Recent { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string FileName { get; set; } = Path.Combine(Path.GetTempPath(), "NuGetDesktop-" + Guid.NewGuid().ToString("N"), "preferences.json");

    // Only the explicit desktop load path may use the user's profile.
    static string DefaultPath => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NuGetDesktop", "preferences.json");

    // Runtime only. A matching display name must never authorize a different endpoint.
    readonly Dictionary<string, PackageSourceCredential> configured = new(StringComparer.Ordinal);
    readonly HashSet<string> imported = new(StringComparer.Ordinal);
    internal bool IsConfigured(Feed feed) => imported.Contains(feed.Address);

    internal void Import(PackageSource item)
    {
        var feed = Feed.Create(item.Name, item.Source, item.IsEnabled);
        imported.Add(feed.Address);
        if (!feed.Local && item.Credentials is { } credentials)
            configured.TryAdd(feed.Address, credentials);
        if (!Hidden.Contains(feed.Address) && !Sources.Any(s => s.Address == feed.Address))
            Sources.Add(feed);
    }

    internal void UpdateCredential(PackageSource source) => configured[source.Source] = source.Credentials!;
    internal PackageSourceCredential? CredentialsFor(Feed feed) => configured.GetValueOrDefault(feed.Address);

    public Catalog OpenCatalog(Feed feed, SessionLogin? login = null)
    {
        if (feed.Local || feed.Authentication == FeedAuth.Anonymous) return new(feed);
        var config = CredentialsFor(feed);
        return feed.Authentication switch
        {
            FeedAuth.Automatic => new(feed, login, config),
            FeedAuth.Config => new(feed, null, config ?? throw new InvalidOperationException("No NuGet.Config credentials match this URL. Edit the source to choose another method.")),
            FeedAuth.GitHub when GitHubPackages.Owner(feed.Address) != null && login != null && login.User.Equals(feed.GitHubUser, StringComparison.OrdinalIgnoreCase) => new(feed, login),
            FeedAuth.GitHub => throw new InvalidOperationException("Reconnect the assigned GitHub account in Settings → Integrations."),
            FeedAuth.Basic or FeedAuth.Token or FeedAuth.GitLab => new(feed, login ?? throw new InvalidOperationException("Sign in again using Edit source.")),
            _ => throw new InvalidOperationException("Unknown authentication method.")
        };
    }

    string? loadedPath;
    byte[]? lastSaved;
    bool readFailed;

    public static Preferences Load(out string warning, string? path = null)
    {
        warning = "";
        var state = new Preferences();
        var isolated = path != null;
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                using var reader = new StreamReader(new MemoryStream(bytes));
                state = JsonSerializer.Deserialize(reader.ReadToEnd(), AppJson.Default.Preferences) ?? throw new JsonException();
                state.lastSaved = bytes;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            state.readFailed = true;
            warning = "Could not read preferences. Using configured NuGet sources without saving changes.";
        }
        try
        {
            state.FileName = state.loadedPath = path;
            if (isolated) return state;
            // A desktop launch directory is not a solution root.
            var settings = Settings.LoadDefaultSettings(null);
            foreach (var item in new PackageSourceProvider(settings).LoadPackageSources())
            {
                try
                {
                    if (!OperatingSystem.IsWindows() && item.Credentials == null &&
                        NuGetAccess.Read(GroupFeeds.ConfigPath, item.Source) is { } login)
                        NuGetAccess.Attach(item, login);
                    state.Import(item);
                }
                catch (ArgumentException) { warning = "Skipped unsupported NuGet sources. Use HTTPS or a local folder."; }
            }
        }
        catch { warning = "Could not read NuGet configuration. Check your NuGet.Config."; }
        return state;
    }

    public void Save()
    {
        // Never allow a synthetic profile or a stale second window to replace the user's preferences.
        if (readFailed || (loadedPath == null && Path.GetFullPath(FileName).Equals(DefaultPath, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Cannot overwrite a profile that was not loaded.");
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, AppJson.Default.Preferences);
        var temp = FileName + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (loadedPath == FileName)
            {
                if (lastSaved == null ? File.Exists(FileName) : !File.ReadAllBytes(FileName).AsSpan().SequenceEqual(lastSaved))
                    throw new IOException("Preferences changed in another window.");
            }
            File.Move(temp, FileName, loadedPath != FileName || lastSaved != null);
            lastSaved = bytes;
            loadedPath = FileName;
        }
        finally { File.Delete(temp); }
    }
}

public sealed class SessionLogin(string user, string password)
{
    public string User { get; } = user;
    public string Password { get; } = password;
}
