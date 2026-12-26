using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Velopack;

namespace NuGetDesktop;

public sealed partial class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
#if STARTUP_PROBE
        if (args is ["--registry-probe", var result])
        {
            RegistryProbe.Run(result).GetAwaiter().GetResult();
            return;
        }
#endif
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) Diagnostics.Write(error);
        };
        VelopackApp.Build().Run();
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    public override void Initialize()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        Resources["WhiteMark"] = Avalonia.Media.Brushes.White;
        Resources["BlackMark"] = Avalonia.Media.Brushes.Black;
        Resources["ControlCornerRadius"] = new CornerRadius(8);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string? profile = null;
#if AUTOMATION
            var endpoint = DesktopAutomation.Start(
                new DesktopAutomationOptions { AppName = "nuget-desktop" });
            if (endpoint != null)
            {
                var folder = Environment.GetEnvironmentVariable("NUGET_DESKTOP_TEST_DATA")
                    ?? Directory.CreateTempSubdirectory("NuGetDesktop-").FullName;
                profile = Path.Combine(folder, "preferences.json");
            }
#endif
#if STARTUP_PROBE
            if (desktop.Args is ["--startup-probe", var folderPath])
                profile = Path.Combine(folderPath, "preferences.json");
#endif
            var state = Preferences.Load(out var warning, profile);
            Themes.Apply(this, state.Theme, state.Accent, state.AccentSelection);
            if (PlatformSettings != null)
                PlatformSettings.ColorValuesChanged += (_, _) =>
                {
                    if (state.Theme == Themes.System && desktop.MainWindow is Shell shell) shell.ApplyAppearance();
                };
            desktop.MainWindow = new Shell(state, warning, desktop.Args ?? []);
#if STARTUP_PROBE
            if (desktop.Args is ["--startup-probe", _] && profile != null)
                StartupProbe.Run((Shell)desktop.MainWindow, profile);
#endif
        }
        base.OnFrameworkInitializationCompleted();
    }
}
