#if STARTUP_PROBE
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using System.Diagnostics;
namespace NuGetDesktop;

internal static class StartupProbe
{
    internal static void CheckKeychain(Guid id, string step)
    {
        const string address = "https://registry.invalid/test";
        var profile = Path.Combine(Path.GetTempPath(), $"probe-{id:N}.json");
        var vault = new CredentialVault(profile);
        bool Matches(string password) => vault.Load<SessionLogin>("feed", address)?.Password == password;
        bool passed = step switch
        {
            "create" => vault.Load<SessionLogin>("feed", address) == null &&
                        vault.Store("feed", address, new SessionLogin("fixture", "dummy-1")),
            "replace" => Matches("dummy-1") &&
                         vault.Load<SessionLogin>("feed", address + "/other") == null &&
                         new CredentialVault(profile + ".other").Load<SessionLogin>("feed", address) == null &&
                         vault.Store("feed", address, new SessionLogin("fixture", "dummy-2")),
            "delete" => Matches("dummy-2") && vault.Forget("feed", address),
            "absent" => vault.Load<SessionLogin>("feed", address) == null,
            "cleanup" => vault.Forget("feed", address),
            _ => false
        };
        if (!passed) throw new InvalidOperationException("Keychain probe failed");
        Console.WriteLine($"PASS Keychain {step}");
    }

    internal static void Run(Shell shell, string profile)
    {
        shell.Opened += async (_, _) =>
        {
            using var process = Process.GetCurrentProcess();
            var start = process.StartTime.ToUniversalTime();
            double Elapsed() => (DateTime.UtcNow - start).TotalMilliseconds;
            var opened = Elapsed();
            async Task<Button?> Find(string name)
            {
                for (int i = 0; i < 500; i++)
                {
                    if (shell.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name) is { } button) return button;
                    await Task.Delay(15);
                }
                return null;
            }
            if (Environment.GetEnvironmentVariable("NUGET_SCREENSHOTS") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                shell.Width = 1180;
                shell.Height = 720;
                async Task<Button> Capture(string page, string ready)
                {
                    var button = await Find(ready) ?? throw new InvalidOperationException(ready);
                    await Task.Delay(750);
                    var size = PixelSize.FromSize(shell.Bounds.Size, 1);
                    using var bitmap = new RenderTargetBitmap(size);
                    bitmap.Render(shell);
                    using var file = File.Create(Path.Combine(output, page + ".png"));
                    bitmap.Save(file, new PngBitmapEncoderOptions());
                    return button;
                }
                try
                {
                    var package = await Capture("browse", "PackageResult");
                    package.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var inspect = await Capture("package", "InspectFiles");
                    inspect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Capture("inspect", "CheckHealth");
                    await Capture("inspect-repeat", "CheckHealth");
                }
                finally { shell.Close(); }
                return;
            }
            if (Environment.GetEnvironmentVariable("NUGET_DESKTOP_MEMORY_PROBE") == "1")
            {
                async Task Sample(string phase)
                {
                    await Task.Delay(1500);
                    process.Refresh();
                    var heap = GC.GetGCMemoryInfo();
                    File.AppendAllText(profile + ".memory", FormattableString.Invariant(
                        $"{phase} {process.WorkingSet64 >> 20} {process.PrivateMemorySize64 >> 20} {GC.GetTotalMemory(false) >> 20} {heap.TotalCommittedBytes >> 20} {GC.GetTotalAllocatedBytes() >> 20} {GC.CollectionCount(2)}\n"));
                }
                async Task Click(string name)
                {
                    var button = await Find(name) ?? throw new InvalidOperationException(name);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                if (Environment.GetEnvironmentVariable("NUGET_INSPECT_PROBE") is { } path)
                {
                    await Click("NavLocalPackages");
                    await Sample("start");
                    shell.OpenDroppedPackages(path);
                    await Click("InspectLocal");
                    if (await Find("CheckHealth") == null) throw new InvalidOperationException("Inspector unavailable");
                    await Sample("tree");
                    await Click("CheckHealth");
                    for (int i = 0; i < 600 && !shell.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "SHA-256"); i++)
                        await Task.Delay(100);
                    await Sample("health");
                    await Click("NestedBack");
                    await Sample("back");
                    shell.Close();
                    return;
                }
                await Find("PackageResult");
                await Sample("browse");
                for (int i = 1; i <= 5; i++)
                {
                    await Click("PackageResult");
                    if (await Find("InspectFiles") == null) throw new InvalidOperationException("Details unavailable");
                    await Sample($"details-{i}");
                    await Click("PackageBack");
                    await Find("PackageResult");
                    await Task.Delay(300);
                }
                await Sample("back");
                await Task.Delay(5000);
                await Sample("idle");
                shell.Close();
                return;
            }
            var row = await Find("PackageResult");
            var first = Elapsed();
            row?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var ready = row != null && await Find("InspectFiles") != null;
            var detail = Elapsed();
            await Task.Delay(1000);
            process.Refresh();
            File.WriteAllText(profile + ".probe", FormattableString.Invariant($"{opened:F0} {first:F0} {detail:F0} {process.WorkingSet64 / 1048576.0:F1} {ready}"));
            if (!ready) File.WriteAllLines(profile + ".errors", shell.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? ""));
            shell.Close();
        };
    }
}
#endif
