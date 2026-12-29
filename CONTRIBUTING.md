# Contributing

Issues and focused pull requests are welcome. For a bug, include the app version, operating system, feed type, expected behavior and steps to reproduce. Use a public package or a minimal synthetic archive. Remove account names, private source addresses, credentials and internal paths from logs and screenshots.

## Run locally

Install the .NET 10 SDK. From the repository root run

```sh
dotnet restore
dotnet run --project src
dotnet test NuGetDesktop.slnx -c Release
```

Run `dotnet run --project markdown-preview` to work on the renderer independently. The [architecture guide](docs/architecture.md) maps screens to the underlying services.

The default tests use temporary profiles, local package fixtures, in-memory HTTP handlers and Avalonia Headless. Leave live test variables unset for routine runs. The optional GitHub check uses the saved account named by `NUGET_TEST_GITHUB_USER`. The GitLab download comparison uses `NUGET_TEST_GITLAB_GROUP`, `NUGET_TEST_GITLAB_PROJECT`, `NUGET_TEST_GITLAB_PACKAGE` and `NUGET_TEST_GITLAB_VERSION`. Use only accounts and feeds you are authorized to test.

## Measure Windows memory usage

With the Native AOT prerequisites below installed, run these from the repository root in PowerShell.

```powershell
./tools/startup.ps1 -Memory -Online -Runs 1
./tools/startup.ps1 -Memory -Online -Runs 1 -SkipBuild -HardwareAcceleration
```

Each run uses a fresh profile, loads nuget.org, opens the first package five times and returns to the feed after each visit. Omit `-Online` to use a local fixture. Compare the working set and private bytes at the same stages. These are point samples, so brief peaks between samples can be higher. Keep the display size, scaling and package the same when comparing runs.

To compare GPU backends, use the same probe build and change one option at a time.

```powershell
./tools/startup.ps1 -Gpu AngleEgl -CacheMiB 4 -Online -Runs 1 -SkipBuild
```

`-Gpu` accepts `AngleEgl`, `Wgl` or `Vulkan` and disables renderer fallback for that run. Use `-Composition` to request a specific Windows presentation mode or `-Adapter` to match a device description on backends that support adapter selection. Verify the active GPU with Windows GPU process counters. An unsupported combination can fail at startup. The cache option limits Skia GPU resources only. These overrides apply to probe builds with isolated profiles.

## Build a distribution

Native AOT requires the native compiler toolchain for your platform. On Windows install Visual Studio C++ build tools and PowerShell 7.4 or newer. From a clean checkout run

```powershell
./tools/package.ps1 -Version 1.0.0
```

Output goes under `artifacts`. Use a fresh version or a clean output directory. Custom builds have no update feed by default. Distributors can pass their own HTTPS repository URL with `-UpdateFeed`.

Linux and macOS publishes build osslsigncode on the target host. Install CMake, Make or Ninja, curl and a C compiler. Linux builds need OpenSSL 3 and zlib development headers. macOS builds use Homebrew’s `openssl@3` static libraries. Keep the executable and the entire `third-party/osslsigncode` directory in distributions. The first publish downloads the checksum-pinned source archive. For a development-only cross-build, pass `-p:BundleVerifier=false`.

For [native preview packages](docs/packaging.md), build on the matching x64 or ARM64 host. On Linux with Clang installed, use the following command on x64 or substitute `linux-arm64` on ARM64.

```sh
dotnet publish src -c Release -r linux-x64 --self-contained -p:WithAutomation=false -o artifacts/linux
```

Before submitting, run the tests and include a regression test for behavior changes. For UI changes, show the affected view with sample data. Please keep contributions compatible with the [MIT license](LICENSE).
