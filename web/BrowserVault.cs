using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NuGetDesktop;

internal record BrowserLogin(string Kind, string Address, string User, string Secret, GitHubProfile? Profile);

[JsonSerializable(typeof(BrowserLogin[]))]
[JsonSerializable(typeof(BrowserLogin))]
internal partial class VaultJson : JsonSerializerContext { }

internal static partial class BrowserVault
{
    [JSImport("globalThis.nugetVault.publicPreview")]
    private static partial bool IsPublicPreview();

    internal static readonly bool PublicPreview = IsPublicPreview();
    internal const string PreviewNotice = "GitHub Pages supports anonymous feeds only. Use the desktop app for private feeds and connected accounts.";

    [JSImport("globalThis.nugetVault.save")]
    internal static partial Task<bool> Save(string id, string json);

    [JSImport("globalThis.nugetVault.forget")]
    internal static partial Task<bool> Forget(string id);

    [JSImport("globalThis.nugetVault.read")]
    internal static partial Task<string> Read();

    [JSImport("globalThis.nugetVault.watch")]
    internal static partial void Watch([JSMarshalAs<JSType.Function>] Action refresh);

    internal static string Id(string kind, string address) =>
        kind + "/" + (kind == "github" ? address.ToLowerInvariant() : address);
}

public sealed partial class Shell
{
    int refreshVersion;
    async void StartBrowser()
    {
        IsEnabled = false;
        BrowserVault.Watch(() => RefreshBrowserAccounts());
        try { await RestoreBrowserAccounts(); }
        finally { IsEnabled = true; }
        OpenRoute();
    }

    async void RefreshBrowserAccounts()
    {
        if (!await RestoreBrowserAccounts()) return;
        active?.Cancel();
        ResetReads();
        Navigation();
        if (pageTitle == "Settings") Travel(0);
        status.Text = "Saved connections changed in another tab.";
    }

    async Task<bool> RestoreBrowserAccounts()
    {
        var version = ++refreshVersion;
        var json = await BrowserVault.Read();
        if (version != refreshVersion || json.Length == 0) return false;
        BrowserLogin[] entries;
        try { entries = JsonSerializer.Deserialize(json, VaultJson.Default.BrowserLoginArray) ?? []; }
        catch (JsonException) { return false; }

        // Preserve unchecked, tab-only sessions when other tabs update the vault.
        foreach (var address in remembered) sessions.Remove(address);
        foreach (var profile in state.RememberedGitHub) github.Remove(profile.User);
        foreach (var address in state.RememberedGitLab) accounts.Remove(new Uri(address));
        remembered.Clear();
        state.RememberedGitHub.Clear();
        state.RememberedGitLab.Clear();
        foreach (var item in entries)
        {
            if (item == null || string.IsNullOrEmpty(item.Secret) || string.IsNullOrEmpty(item.User)) continue;
            var login = new SessionLogin(item.User, item.Secret);
            switch (item.Kind)
            {
                case "feed" when state.Sources.Any(f => f.Address == item.Address && f.Authentication is FeedAuth.Basic or FeedAuth.Token):
                    if (sessions.TryAdd(item.Address, login)) remembered.Add(item.Address);
                    break;
                case "github" when item.Profile is { } profile && profile.User == item.User &&
                    GitHubPackages.Valid(profile.User) && item.Address == profile.User:
                    if (github.TryAdd(profile.User, (profile, login))) state.RememberedGitHub.Add(profile);
                    break;
                case "gitlab" when Uri.TryCreate(item.Address, UriKind.Absolute, out var server) &&
                    server.Scheme == "https" && server.AbsolutePath == "/" && server.UserInfo + server.Query + server.Fragment == "":
                    if (accounts.TryAdd(server, new(item.User, item.Secret, null, ""))) state.RememberedGitLab.Add(server.AbsoluteUri);
                    break;
            }
        }
        return true;
    }
}
