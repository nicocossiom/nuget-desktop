# Microsoft Store submission

Use **MSIX** for the Store submission. Keep the GitHub installers and portable ZIPs separate. Microsoft signs the Store packages after certification and delivers Store updates.

## Build both native packages

Reserve the app name in [Partner Center](https://partner.microsoft.com/dashboard). Under **Product identity**, copy the public fields exactly, including the `CN=` prefix. Set these GitHub Actions repository variables.

| GitHub variable | Partner Center field |
| --- | --- |
| `STORE_IDENTITY_NAME` | Package/Identity/Name |
| `STORE_PUBLISHER` | Package/Identity/Publisher |
| `STORE_PUBLISHER_DISPLAY_NAME` | Package/Properties/PublisherDisplayName |

Run **Microsoft Store MSIX** from the default branch. Enter a three-part version, leave **test identity** off and download the two workflow artifacts. Extract the MSIX files before uploading. The last component of the four-part Store version is always zero. Increment the version for each update.

The workflow checks the native app and libraries, packs and unpacks each MSIX with the Windows SDK, and compares the executable hashes. A test run with `-TestIdentity` produces `TestOnly-*.msix` for engineering checks. Do not submit those files. For a local test on an x64 Windows machine with PowerShell 7.4+, .NET 10, Visual Studio C++ tools and the Windows SDK, run

```powershell
./tools/store/pack.ps1 -Version 1.1.0 -Architecture x64 -TestIdentity
```

## Submit and test

1. Confirm the reserved display name, publisher, support contact, [privacy notice](store-privacy.md) and listing details. Use the actual public privacy URL once approved. Choose the age rating and markets in Partner Center.
2. Upload both unsigned architecture packages to the same MSIX submission. The Store build omits Velopack and uses manifest associations for `.nupkg`, `.snupkg` and `.nuspec`.
3. Test the packaged app through a private audience or flight before broad release. Check launch, file activation, downloads, the credential store, user NuGet configuration and upgrades. Use a disposable Windows profile and local test feeds. Validate with the Windows App Certification Kit.
4. After publication, confirm the Store ID appears in `winget search "NuGet Desktop" --source msstore`. Link the live listing and exact ID only after verification.

## Listing copy

**Short description**

Search NuGet feeds, compare versions, inspect package contents and publish packages and symbols.

**Description**

NuGet Desktop helps .NET developers decide what to install and check what they ship. Search public and private feeds together, filter by framework, and compare the APIs, dependencies and files in two versions.

Read package documentation, inspect assemblies and symbols, and review package health before publishing. Connect GitHub Packages or GitLab, add local folders and configure compatible feeds for your Windows user. Review uploads to one or more destinations and track the outcome of each package.

Public searches and local inspection require no account. Private registries and publishing may require credentials. NuGet Desktop is an independent open-source project.

**Category** Developer tools

**Support** [Project issues](https://github.com/nicocossiom/nuget-desktop/issues)

## Certification notes

- **runFullTrust** runs an existing Avalonia Win32 desktop application. Users open package files and folders, use Windows Credential Manager and publish to selected feeds. The app does not require elevation.
- **unvirtualizedResources** lets the user explicitly configure feeds in their Windows user NuGet.Config so Visual Studio and the .NET CLI can see them. Windows 11 limits the exclusion to the roaming NuGet directory. Older supported Windows versions use the file-system virtualization opt-out. The app does not opt out of registry virtualization.
- To test without signing in, use nuget.org, search for Serilog and open **Frameworks** and **Inspect files**. Test publication only against a disposable local folder. No production credentials are required.

See the [Microsoft Store readiness checklist](https://learn.microsoft.com/windows/apps/publish/store-readiness-checklist) and [MSIX virtualization reference](https://learn.microsoft.com/windows/msix/desktop/flexible-virtualization).
