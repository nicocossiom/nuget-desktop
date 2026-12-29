#requires -Version 7.4
param([switch]$Jit, [string]$UpdateFeed = "", [Parameter(Mandatory)][string]$Version, [string]$Rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    if ($Rid -ne [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier -or
        $Rid -notmatch '^((win|osx|linux)-(x64|arm64))$') {
        throw 'Package on a matching Windows, macOS or Linux host (x64 or ARM64).'
    }
    $output = "artifacts/$Rid"
    $folder = "$output/app-$Version-" + $(if ($Jit) { "jit" } else { "native" })
    if ($IsWindows) { $env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:Path" }
    dotnet publish src -c Release -r $Rid --self-contained "-p:PublishAot=$(!$Jit)" -p:WithAutomation=false -p:DebugType=none "-p:Version=$Version" "-p:UpdateFeed=$UpdateFeed" -o $folder
    dotnet tool restore
    $icon = if ($IsWindows) { "src/Assets/NuGetDesktop.ico" } elseif ($IsMacOS) { "src/Assets/NuGetDesktop.icns" } else { "src/Assets/NuGetDesktop.png" }
    $packId = if ($IsWindows -and $Version -like '*-preview.*') { 'NuGetDesktopPreview' } else { 'NuGetDesktop' }
    $channel = @()
    if ($Rid -eq 'win-arm64') { $channel = @('--channel', 'win-arm64') }
    dotnet vpk pack --packId $packId @channel --packTitle 'NuGet Desktop' --packAuthors 'Nicolás Cossío' --packVersion $Version --runtime $Rid --packDir $folder --mainExe $(if ($IsWindows) { 'NuGetDesktop.exe' } else { 'NuGetDesktop' }) --icon $icon --outputDir "$output/packages-$Version"
    if ($IsMacOS) {
        $packages = "$output/packages-$Version"
        $pkg = @(Get-ChildItem -LiteralPath $packages -Filter '*.pkg')
        if ($pkg.Count -ne 1) { throw 'Expected one Velopack installer.' }
        bash tools/package-dmg.sh $pkg[0].FullName "$packages/NuGetDesktop-$Version-$Rid.dmg"
    }
} finally { Pop-Location }
