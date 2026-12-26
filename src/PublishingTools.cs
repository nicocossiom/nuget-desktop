using Avalonia.Controls;
using NuGet.Versioning;
namespace NuGetDesktop;

public sealed partial class Shell
{
    internal static async Task<List<string>> PublishWarnings(Archive package, Catalog catalog, IEnumerable<Archive> batch, CancellationToken ct)
    {
        var warnings = new List<string>();
        if (package.Symbols) return warnings;
        var m = package.Manifest;
        bool Missing(string? path) => string.IsNullOrWhiteSpace(path) || !package.Files.Contains(path.TrimStart('/'));
        if (Missing(m.GetReadme())) warnings.Add("Missing README");
        if (Missing(m.GetIcon())) warnings.Add("Missing embedded icon");
        if (m.GetLicenseMetadata() == null && string.IsNullOrWhiteSpace(m.GetLicenseUrl())) warnings.Add("Missing license");
        if (string.IsNullOrWhiteSpace(m.GetRepositoryMetadata()?.Url)) warnings.Add("Missing repository");
        if (string.IsNullOrWhiteSpace(m.GetDescription())) warnings.Add("Missing description");
        foreach (var dep in m.GetDependencyGroups().SelectMany(g => g.Packages).Distinct())
        {
            ct.ThrowIfCancellationRequested();
            var range = dep.VersionRange ?? VersionRange.All;
            if (batch.Any(x => !x.Symbols && x.Identity.Id.Equals(dep.Id,StringComparison.OrdinalIgnoreCase) && range.Satisfies(x.Identity.Version))) continue;
            try
            {
                if (!(await catalog.Versions(dep.Id,ct)).Any(x => range.Satisfies(x.Identity.Version)))
                    warnings.Add($"{dep.Id} {DependencyRange(range)} unavailable here");
            }
            catch (Exception) when (!ct.IsCancellationRequested) { warnings.Add($"Could not verify {dep.Id}"); }
        }
        return warnings;
    }

    void Listing(Feed feed, string package = "", string selected = "")
    {
        Nested("Manage listing", feed.Name);
        var id = new TextBox { Text = package, PlaceholderText = "Package ID" };
        var version = new TextBox { Text = selected, PlaceholderText = L("Version") };
        var secret = new TextBox { PasswordChar = '•', PlaceholderText = "API key if required" };
        var choice = new ComboBox { ItemsSource = new[] { "Relist", PackageDisk.Public(feed) ? "Unlist" : "Delete or unlist" }, SelectedIndex = 0 };
        var confirmation = Stack(8);
        void Reset() => confirmation.Children.Clear();
        id.TextChanging += (_,_) => Reset();
        version.TextChanging += (_,_) => Reset();
        secret.TextChanging += (_,_) => Reset();
        choice.SelectionChanged += (_,_) => Reset();
        Add(Label(feed.Address,13,"Muted"),id,version,secret,choice, Button("Review change", () =>
        {
            Reset();
            var name = id.Text?.Trim() ?? "";
            if (!NuGet.Packaging.PackageIdValidator.IsValidPackageId(name) || !NuGetVersion.TryParse(version.Text, out var v))
            { confirmation.Children.Add(Label("Enter a valid ID and version.",14,"Fail")); return; }
            var relist = choice.SelectedIndex == 0;
            confirmation.Children.Add(Label($"{choice.SelectedItem} {name} {v} on {feed.Name}?",17));
            if (!relist) confirmation.Children.Add(Label(PackageDisk.Public(feed) ? "This hides the version from search." :
                "This registry may permanently delete the package. This cannot be undone.",14,"Fail"));
            confirmation.Children.Add(Button("Confirm " + choice.SelectedItem!.ToString()!.ToLowerInvariant(), () =>
            {
                var key = secret.Text ?? "";
                secret.Text = "";
                Reset();
                Work("Changing listing", async ct =>
                {
                    var client = await Client(feed, ct, fresh:true);
                    await client.ChangeListing(name,v,relist,key,ct);
                    ResetReads();
                    status.Text = $"Registry accepted the change for {name} {v}.";
                });
            }, true));
        }), confirmation);
    }

    void PublishHistory()
    {
        Record("Publishing history", PublishHistory);
        Start("Publishing history");
        Add(Button("Clear history", () => { state.Publications.Clear(); Save(); PublishHistory(); }));
        foreach (var entry in state.Publications) Add(SettingRow(Label(entry)));
        if (state.Publications.Count == 0) Add(Label("No uploads recorded.",14,"Muted"));
    }
}
