using Avalonia.Controls;
using NuGet.Common;
using NuGet.Configuration;
using System.Net;

namespace NuGetDesktop;

internal static class GroupFeeds
{
    internal static async Task<(List<Feed> Feeds, int Unavailable)> Find(HttpClient http, Uri server, string token, CancellationToken ct)
    {
        var groups = await GitLabRegistry.Discover(http, server, token, null, true, "", ct);
        var found = new List<Feed>();
        int unavailable = 0;
        // GitLab's group packages endpoint includes descendants. Only descend when
        // the parent has no NuGet packages or cannot be queried by this account.
        foreach (var level in groups.GroupBy(g => g.Name.Count(c => c == '/')).OrderBy(g => g.Key))
        {
            var pending = level.Where(g => !found.Any(p => g.Name.StartsWith(p.Name + "/", StringComparison.OrdinalIgnoreCase))).ToArray();
            foreach (var batch in pending.Chunk(4))
            {
                var results = await Task.WhenAll(batch.Select(async group =>
                {
                    var id = new Uri(group.Address).Segments[4].TrimEnd('/');
                    try
                    {
                        var packages = await GitLabRegistry.Get(http, server,
                            $"groups/{id}/packages?package_type=nuget&exclude_subgroups=false&per_page=1", token, ct);
                        return packages.EnumerateArray().Any(p => p.GetProperty("package_type").GetString() == "nuget") ? group : null;
                    }
                    catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                    {
                        Interlocked.Increment(ref unavailable);
                        return null;
                    }
                }));
                found.AddRange(results.OfType<Feed>());
            }
        }
        return (found, unavailable);
    }

    internal static string ConfigPath => Path.Combine(NuGetEnvironment.GetFolderPath(NuGetFolderPath.UserSettingsDirectory), Settings.DefaultSettingsFileName);

    static void ReplaceUnchanged(string temp, string path, byte[] original, string? backup)
    {
        for (int attempt = 0; ; attempt++)
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
                throw new IOException("NuGet.Config changed during setup.");
            try { File.Replace(temp, path, backup); return; }
            // Windows may briefly lock a newly written config. Retry only an unchanged file.
            catch (IOException ex) when (attempt < 3 && (ex.HResult & 0xffff) is 32 or 1175 && File.Exists(temp))
            {
                Thread.Sleep(20 << attempt);
            }
        }
    }

    internal static List<PackageSource> ReplaceToken(string path, Uri server, string user, string old, string replacement)
    {
        if (!File.Exists(path)) return [];
        if (!OperatingSystem.IsWindows())
        {
            var config = Settings.LoadSpecificSettings(Path.GetDirectoryName(path)!, Path.GetFileName(path));
            var updated = new List<PackageSource>();
            foreach (var item in new PackageSourceProvider(config).LoadPackageSources())
            {
                if (GitLabRegistry.Server(new Feed(item.Name, item.Source)) != server ||
                    NuGetAccess.Read(path, item.Source) is not { } prior || prior.User != user || prior.Password != old) continue;
                var next = new SessionLogin(user, replacement);
                NuGetAccess.Save(path, item.Source, next);
                NuGetAccess.Attach(item, next);
                updated.Add(item);
            }
            return updated;
        }
        var dir = Path.GetDirectoryName(path)!;
        var original = File.ReadAllBytes(path);
        var temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, original);
            var settings = Settings.LoadSpecificSettings(dir, Path.GetFileName(temp));
            var changed = new List<PackageSource>();
            foreach (var source in new PackageSourceProvider(settings).LoadPackageSources())
            {
                if (GitLabRegistry.Server(new Feed(source.Name, source.Source)) != server ||
                    source.Credentials is not { IsPasswordClearText: false } prior ||
                    prior.Username != user || prior.Password != old) continue;
                var credential = PackageSourceCredential.FromUserInput(source.Name, user, replacement, false, "basic");
                if (credential.IsPasswordClearText) throw new InvalidOperationException();
                settings.AddOrUpdate("packageSourceCredentials", new CredentialsItem(source.Name,
                    user, credential.PasswordText, false, "basic"));
                source.Credentials = credential;
                changed.Add(source);
            }
            if (changed.Count == 0) return changed;
            settings.SaveToDisk();
            ReplaceUnchanged(temp, path, original, null);
            return changed;
        }
        finally { File.Delete(temp); }
    }

    internal static string SetupMessage(string user) =>
        !OperatingSystem.IsWindows()
            ? $"Add the feed to {ConfigPath}, install the NuGet Desktop credential provider for dotnet (.NET 10 or later), and save {user}’s token in {CredentialVault.Name}? It retains all permissions after app sign-out. Existing settings are backed up."
            : $"Save {user}’s token with all its permissions encrypted in {ConfigPath} for your Windows user? It stays there after sign-out. Existing settings are backed up.";

    internal static PackageSource AddToUserConfig(string path, Feed feed, SessionLogin login)
    {
        if (OperatingSystem.IsBrowser()) throw new PlatformNotSupportedException();
        var credentials = OperatingSystem.IsWindows() ? PackageSourceCredential.FromUserInput(feed.Name, login.User, login.Password, false, "basic") : null;
        if (credentials?.IsPasswordClearText == true) throw new InvalidOperationException("Encrypted storage is unavailable.");
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var original = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
                stream.Write(original ?? "<configuration />"u8.ToArray());
            var settings = Settings.LoadSpecificSettings(dir, Path.GetFileName(temp));
            var provider = new PackageSourceProvider(settings);
            var matches = provider.LoadPackageSources().Where(s => s.Name.Equals(feed.Name, StringComparison.OrdinalIgnoreCase) ||
                s.Source.Equals(feed.Address, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1 || matches.Length == 1 && (matches[0].Name != feed.Name ||
                matches[0].Source != feed.Address || matches[0].Credentials != null || !matches[0].IsEnabled))
                throw new InvalidOperationException("This feed name or URL is already configured. Existing settings were preserved.");
            var source = new PackageSource(feed.Address, feed.Name) { Credentials = credentials };
            if (matches.Length == 0) provider.AddPackageSource(source);
            else if (credentials != null)
            {
                settings.AddOrUpdate("packageSourceCredentials", new CredentialsItem(feed.Name,
                    credentials.Username, credentials.PasswordText, credentials.IsPasswordClearText, "basic"));
                settings.SaveToDisk();
            }
            if (credentials == null)
            {
                if (NuGetAccess.Read(path, feed.Address) != null)
                    throw new InvalidOperationException("Credentials already exist for this feed.");
                NuGetAccess.Install(path);
                NuGetAccess.Save(path, feed.Address, login);
                NuGetAccess.Attach(source, login);
            }
            try
            {
                if (original == null) File.Move(temp, path);
                else ReplaceUnchanged(temp, path, original, path + "." + Guid.NewGuid().ToString("N") + ".bak");
            }
            catch
            {
                if (credentials == null) new CredentialVault(path).Forget("nuget", new Uri(feed.Address).AbsoluteUri);
                throw;
            }
            return source;
        }
        finally { File.Delete(temp); }
    }
}

public sealed partial class Shell
{
    Control GroupRecommendations(Uri server, GitAccount account, bool start)
    {
        var output = Stack(8);
        void Find() => Work("Checking group registries", async ct =>
        {
            output.Children.Clear();
            var result = await GroupFeeds.Find(GitLabRegistry.Http, server, await ApiToken(server, ct), ct);
            ct.ThrowIfCancellationRequested();
            if (accounts.GetValueOrDefault(server) != account) return;
            if (result.Feeds.Count == 0) output.Children.Add(Label("No accessible group feeds with NuGet packages found.", 13, "Muted"));
            if (result.Unavailable > 0) output.Children.Add(Label($"Could not check {result.Unavailable} groups. You can still search manually.", 13, "Muted"));
            foreach (var feed in result.Feeds)
            {
                var row = Stack(6);
                row.Name = "GroupFeed_" + new Uri(feed.Address).Segments[4].TrimEnd('/');
                output.Children.Add(row);
                void Draw()
                {
                    row.Children.Clear();
                    var existing = state.Sources.FirstOrDefault(f => !f.Local && Uri.TryCreate(f.Address, UriKind.Absolute, out var u) && u == new Uri(feed.Address));
                    var source = existing ?? feed;
                    row.Children.Add(Label(feed.Name, 15));
                    if (existing != null)
                        row.Children.Add(Label($"{existing.Name} · {(existing.Enabled ? AuthSource(existing) : "Disabled")}", 13, "Muted"));
                    var configured = state.IsConfigured(source);
                    if (configured && state.CredentialsFor(source) != null)
                    {
                        row.Children.Add(Label("Already in NuGet.Config", 13, "Muted"));
                        if (existing == null) row.Children.Add(Button("Show in app", Add));
                        return;
                    }
                    if (state.Sources.Any(s => s != existing && s.Name.Equals(source.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        row.Children.Add(Label("Source name already in use.", 13, "Muted"));
                        return;
                    }
                    var actions = new WrapPanel();
                    row.Children.Add(actions);
                    void Add()
                    {
                        if (existing == null)
                        {
                            state.Hidden.Remove(feed.Address);
                            state.Sources.Add(feed);
                            Save();
                            Navigation();
                        }
                        Draw();
                    }
                    if (existing == null) actions.Children.Add(Button("Add to app", Add, true));
                    if (OperatingSystem.IsBrowser() || account.Session != null || !source.Enabled) return;
                    actions.Children.Add(Button(configured ? "Add NuGet credentials…" : "Set up for NuGet…", () =>
                    {
                        row.Children.Remove(actions);
                        row.Children.Add(Label($"{source.Name} · {source.Address}", 13));
                        row.Children.Add(Label(GroupFeeds.SetupMessage(account.User), 13, "Muted"));
                        row.Children.Add(Row(Button("Cancel", Draw), Button(configured ? "Save credentials" : "Add source", () =>
                        {
                            if (accounts.GetValueOrDefault(server) != account) return;
                            if (account.Reconnect || account.Info?.IsExpired(Today) == true || rotating)
                            {
                                status.Text = "Check your GitLab connection before saving credentials.";
                                return;
                            }
                            try
                            {
                                var added = GroupFeeds.AddToUserConfig(GroupFeeds.ConfigPath, source, new SessionLogin(account.User, account.Token));
                                Add();
                                state.Import(added);
                            }
                            catch (Exception)
                            {
                                status.Text = "Could not add source. Check for an existing name or URL and file permissions.";
                                return;
                            }
                            Draw();
                        }, true)));
                    }));
                }
                Draw();
            }
        });
        var find = Button("Find group feeds", Find);
        if (start) Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (find.IsLoaded && accounts.GetValueOrDefault(server) == account) Find();
        }, Avalonia.Threading.DispatcherPriority.Background);
        return Stack(8, find, output);
    }
}
