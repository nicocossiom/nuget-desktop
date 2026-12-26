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

## Build a distribution

Native AOT requires the native compiler toolchain for your platform. On Windows install Visual Studio C++ build tools and PowerShell 7.4 or newer. From a clean checkout run

```powershell
./tools/package.ps1 -Version 1.0.0
```

Output goes under `artifacts`. Use a fresh version or a clean output directory. Custom builds have no update feed by default. Distributors can pass their own HTTPS repository URL with `-UpdateFeed`.

On Linux x64 install Clang and zlib development headers, then run

```sh
dotnet publish src -c Release -r linux-x64 --self-contained -p:WithAutomation=false -o artifacts/linux
```

Before submitting, run the tests and include a regression test for behavior changes. For UI changes, show the affected view with sample data. Please keep contributions compatible with the [MIT license](LICENSE).
