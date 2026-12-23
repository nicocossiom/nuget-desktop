#if STARTUP_PROBE
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using System.Diagnostics;
namespace NuGetDesktop;

internal static class StartupProbe
{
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
