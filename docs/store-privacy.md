# NuGet Desktop for Windows — privacy notice

NuGet Desktop is an independent, open-source application. This notice covers the Windows Microsoft Store build.

## Network requests

The app contacts enabled package sources to browse, search, retrieve metadata and download packages. These services receive your network address and request details, which may include search terms, package identifiers and versions. Connected GitHub and GitLab accounts are used to access the services you configure. If enabled, token renewal contacts the corresponding GitLab server.

Remote icons and README images can send requests to third-party hosts. You can turn them off in **Settings → Package sources**. Opening linked sources or verifying source files can contact code hosting services. Publishing sends the selected package files, symbols and required authentication information to the destinations you confirm.

## Local storage and controls

Preferences, source addresses, favorites, history and diagnostic information can be saved on this computer. The app can cache downloaded packages, including unencrypted copies of private packages. You can disable caching and clear the package cache in **Settings → Package sources**.

Remembered account credentials use Windows Credential Manager. You can forget a saved login or sign out in the app. A token saved separately to your Windows user NuGet.Config remains there after signing out. Remove that entry separately and revoke tokens with the issuing provider if needed. Copies of existing configuration may remain in backups.

Microsoft manages Store installation and updates. Connected registries, external sites and Microsoft process requests under their respective privacy policies.

## Contact

For questions, use the [project issue tracker](https://github.com/nicocossiom/nuget-desktop/issues). Issues are public. Do not include passwords, tokens, private feeds, package files or personal details.
