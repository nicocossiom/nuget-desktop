using Avalonia.Controls;
using Avalonia.Media;
using Microsoft.Win32;
using System.Reflection;
#if !BROWSER && !STORE_BUILD
using Velopack;
#endif

namespace NuGetDesktop;

internal static class Diagnostics
{
    internal static string Summary(Exception error) =>
        $"{DateTime.UtcNow:O} {typeof(App).Assembly.GetName().Version} {Environment.OSVersion.Platform} {error.GetType().Name} 0x{error.HResult:X8}\n" +
        string.Join("\n", new System.Diagnostics.StackTrace(error, false).GetFrames().Take(32)
            .Select(f => System.Diagnostics.DiagnosticMethodInfo.Create(f))
            .Where(m => m?.DeclaringAssemblyName?.Split(',')[0] == typeof(App).Assembly.GetName().Name)
            .Select(m => $"{m!.DeclaringTypeName}.{m.Name}"));

    internal static void Write(Exception error)
    {
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NuGetDesktop"));
            File.WriteAllText(Path.Combine(dir.FullName, "last-crash.txt"), Summary(error));
        }
        catch { /* Reporting must never hide the original failure. */ }
    }
}

public sealed partial class Shell
{
    static readonly string? UpdateFeed = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "UpdateFeed")?.Value;

    internal static Uri? ReleaseSource(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo + uri.Query + uri.Fragment == "" ? uri : null;

#if BROWSER || STORE_BUILD
    Task UpdateOnExit() => Task.CompletedTask;
#else
    async Task UpdateOnExit()
    {
        if (ReleaseSource(UpdateFeed) is not { } uri) return;
        var ct = lifetime.Token;
        try
        {
            var manager = uri.IsDefaultPort && uri.Host == "github.com" &&
                uri.AbsolutePath.Trim('/').Split('/') is [_, _] && uri.Query + uri.Fragment == ""
                ? new UpdateManager(new Velopack.Sources.GithubSource(uri.AbsoluteUri.TrimEnd('/'),
                    null,
                    typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                        .Any(a => a.Key == "PreviewUpdates" && a.Value == "true")))
                : new UpdateManager(uri.AbsoluteUri);
            if (!manager.IsInstalled) return;
            var update = await manager.CheckForUpdatesAsync();
            if (update == null || !state.AutoUpdate || ct.IsCancellationRequested) return;
            await manager.DownloadUpdatesAsync(update, null, ct);
            if (!state.AutoUpdate || ct.IsCancellationRequested) return;
            Closed += (_, _) =>
            {
                if (!state.AutoUpdate) return;
                try { manager.WaitExitThenApplyUpdates(update.TargetFullRelease, true, false); }
                catch (Exception ex) { Diagnostics.Write(ex); }
            };
            Notify($"Update {update.TargetFullRelease.Version} will install when you exit.");
        }
        catch (Exception) { if (!ct.IsCancellationRequested) Notify("Could not check or download the application update."); }
    }

#endif
    Control SystemSettings()
    {
#if STORE_BUILD
        return Card(Label(L("Microsoft Store manages updates for this installation."), 13, "Muted"));
#else
        var updates = new CheckBox { Content = L("Automatically install updates on exit"), IsEnabled = ReleaseSource(UpdateFeed) != null,
            IsChecked = ReleaseSource(UpdateFeed) != null && state.AutoUpdate };
        updates.IsCheckedChanged += (_,_) => { state.AutoUpdate = updates.IsChecked == true; Save(); };
        var options = Stack(8, updates);
        if (ReleaseSource(UpdateFeed) == null) options.Children.Add(Label(L("This build has no release feed configured."),13,"Muted"));
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is string exe &&
            Path.GetFileName(exe).Equals("NuGetDesktop.exe", StringComparison.OrdinalIgnoreCase))
            options.Children.Add(Button("Add to Open with for .nupkg, .snupkg and .nuspec", () =>
            {
                if (!OperatingSystem.IsWindows()) return;
                try
                {
                    using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
                    using var command = classes.CreateSubKey(@"NuGetDesktop.Package\shell\open\command");
                    command.SetValue("", $"\"{exe}\" \"%1\"");
                    foreach (var ext in new[] { ".nupkg", ".snupkg", ".nuspec" })
                    {
                        using var open = classes.CreateSubKey(ext + @"\OpenWithProgids");
                        open.SetValue("NuGetDesktop.Package", Array.Empty<byte>(), RegistryValueKind.None);
                    }
                    status.Text = "Added to Open with. Your default apps are unchanged.";
                }
                catch (Exception) { status.Text = "Windows could not register the file types."; }
            }));
        return Card(options);
#endif
    }

    void OpenManifest(string path)
    {
        Record(Path.GetFileName(path), () => OpenManifest(path), symbol: PageSymbol("Inspect files"));
        Start("Inspect files");
        Add(Label(Path.GetFileName(path)));
        Work("Reading manifest", async ct =>
        {
            await using var stream = File.OpenRead(path);
            if (stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("Manifest exceeds 2 MiB.");
            using var reader = new StreamReader(stream);
            var text = await reader.ReadToEndAsync(ct);
            ct.ThrowIfCancellationRequested();
            var preview = new SelectableTextBlock { FontFamily = FontFamily.Parse("Consolas, Menlo, monospace"), TextWrapping = TextWrapping.Wrap };
            if (Markdown.MarkdownView.HighlightFile(path, text, ((ISolidColorBrush)Brush("Panel")).Color) is { } runs)
                preview.Inlines = runs;
            else preview.Text = text;
            Add(Card(preview));
        });
    }
}
