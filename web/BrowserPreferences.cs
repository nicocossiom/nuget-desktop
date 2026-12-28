using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;

namespace NuGetDesktop;

internal static partial class BrowserPreferences
{
    internal const string PublicFeed = "https://api.nuget.org/v3/index.json";

    [JSImport("globalThis.nugetLoad")]
    private static partial string? Read();

    [JSImport("globalThis.nugetSave")]
    private static partial bool Write(string json);

    internal static Preferences Load()
    {
        try
        {
            if (Read() is { } json && JsonSerializer.Deserialize(json, AppJson.Default.Preferences) is { } saved)
            {
                foreach (var feed in saved.Sources)
                    Feed.Create(feed.Name, feed.Address);
                saved.DiskCache = saved.CacheOtherFeeds = false;
                saved.RememberedGitHub.Clear();
                saved.RememberedGitLab.Clear();
                return saved;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException)
        {
            Console.Error.WriteLine("Unable to load saved browser settings.");
        }
        var state = new Preferences
        {
            DiskCache = false, CacheOtherFeeds = false, LoadRemoteImages = false,
            Sources = [new Feed("nuget.org", PublicFeed) { Authentication = FeedAuth.Anonymous }]
        };
        state.FeedSymbols[PublicFeed] = "Package";
        Save(state);
        return state;
    }

    // Logins live in Shell's session dictionaries, outside the Preferences model.
    internal static bool Save(Preferences state) => Write(JsonSerializer.Serialize(state, AppJson.Default.Preferences));
}
