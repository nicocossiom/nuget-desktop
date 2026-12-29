using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
#if BROWSER
using Avalonia.Browser;
#elif !STORE_BUILD
using Velopack;
#endif

namespace NuGetDesktop;

public sealed partial class App : Application
{
    Preferences preferences = null!;
    string startupWarning = "";

#if BROWSER
    public static Task Main(string[] args) =>
        AppBuilder.Configure<App>().WithInterFont().StartBrowserAppAsync("app");
#else
    [STAThread]
    public static void Main(string[] args)
    {
#if STARTUP_PROBE
        if (OperatingSystem.IsMacOS() && args is ["--keychain-probe", var profileId, var step])
        {
            StartupProbe.CheckKeychain(Guid.Parse(profileId), step);
            return;
        }
        if (args is ["--trust-probe", var packagePath, var output])
        {
            var package = Archive.InspectFile(packagePath);
            File.WriteAllText(output, AssemblyTrust.Verify(package, package.Files.First(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))));
            return;
        }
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
#if !STORE_BUILD
        VelopackApp.Build().Run();
#endif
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
        if (args is ["--startup-probe", var folderPath])
            profile = Path.Combine(folderPath, "preferences.json");
#endif
        var state = Preferences.Load(out var warning, profile);
        var builder = AppBuilder.Configure(() => new App { preferences = state, startupWarning = warning }).UsePlatformDetect();
        // Avalonia selects its renderer before the main window is created.
        if (OperatingSystem.IsMacOS() && !state.HardwareAcceleration)
            builder.With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
        else if (OperatingSystem.IsLinux() && !state.HardwareAcceleration)
            builder.With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] });
        else if (OperatingSystem.IsWindows() && !state.HardwareAcceleration)
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
#if STARTUP_PROBE
        else if (OperatingSystem.IsWindows() && profile != null &&
            Enum.TryParse<Win32RenderingMode>(Environment.GetEnvironmentVariable("NUGET_PROBE_GPU"), out var mode))
        {
            // Require the requested backend. A software fallback would invalidate GPU measurements.
            var options = new Win32PlatformOptions { RenderingMode = [mode] };
            if (Enum.TryParse<Win32CompositionMode>(Environment.GetEnvironmentVariable("NUGET_PROBE_COMPOSITION"), out var composition))
                options.CompositionMode = [composition];
            if (Environment.GetEnvironmentVariable("NUGET_PROBE_ADAPTER") is { Length: > 0 } adapter)
                options.GraphicsAdapterSelectionCallback = devices =>
                {
                    for (int i = 0; i < devices.Count; i++)
                        if (devices[i].Description?.Contains(adapter, StringComparison.OrdinalIgnoreCase) == true)
                            return i;
                    throw new InvalidOperationException("Requested GPU unavailable.");
                };
            builder.With(options);
            if (int.TryParse(Environment.GetEnvironmentVariable("NUGET_PROBE_CACHE"), out var mib))
                builder.With(new SkiaOptions { MaxGpuResourceSizeBytes = mib * 1024L * 1024 });
        }
#endif
        else if (OperatingSystem.IsLinux() && state.PreferredGpu is { Length: > 0 } linuxGpu)
            GraphicsAdapters.PreferLinuxDevice(linuxGpu);
        else if (OperatingSystem.IsWindows() && state.PreferredGpu is { Length: > 0 } gpu)
            builder.With(new Win32PlatformOptions
            {
                GraphicsAdapterSelectionCallback = devices => GraphicsAdapters.Select(devices, gpu)
            });
        builder.StartWithClassicDesktopLifetime(args);
    }

#endif
    public override void Initialize()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
        Resources["WhiteMark"] = Avalonia.Media.Brushes.White;
        Resources["BlackMark"] = Avalonia.Media.Brushes.Black;
        Resources["ControlCornerRadius"] = new CornerRadius(8);
    }

    public override void OnFrameworkInitializationCompleted()
    {
#if BROWSER
        if (ApplicationLifetime is ISingleViewApplicationLifetime browser)
        {
            var state = BrowserPreferences.Load();
            Themes.Apply(this, state.Theme, state.Accent, state.AccentSelection);
            browser.MainView = new Shell(state, "");
            if (PlatformSettings != null)
                PlatformSettings.ColorValuesChanged += (_, _) =>
                {
                    if (state.Theme == Themes.System && browser.MainView is Shell shell) shell.ApplyAppearance();
                };
        }
#else
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var state = preferences;
            Themes.Apply(this, state.Theme, state.Accent, state.AccentSelection);
            if (PlatformSettings != null)
                PlatformSettings.ColorValuesChanged += (_, _) =>
                {
                    if (state.Theme == Themes.System && desktop.MainWindow is Shell shell) shell.ApplyAppearance();
                };
            desktop.MainWindow = new Shell(state, startupWarning, desktop.Args ?? []);
            if (OperatingSystem.IsMacOS() && this.TryGetFeature<IActivatableLifetime>() is { } activation)
                activation.Activated += (_, e) =>
                {
                    if (e is FileActivatedEventArgs files && desktop.MainWindow is Shell window)
                        window.OpenExternalFiles(files.Files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
                };
#if STARTUP_PROBE
            if (desktop.Args is ["--startup-probe", _])
                StartupProbe.Run((Shell)desktop.MainWindow, state.FileName);
#endif
        }
#endif
        base.OnFrameworkInitializationCompleted();
    }
}
