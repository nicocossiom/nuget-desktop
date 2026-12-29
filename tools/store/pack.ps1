#requires -Version 7.4
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][ValidateSet('x64','arm64')][string]$Architecture,
    [string]$IdentityName, [string]$Publisher, [string]$PublisherDisplayName,
    [switch]$TestIdentity
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows) { throw 'MakeAppx requires Windows.' }
$root = Resolve-Path "$PSScriptRoot/../.."
$kit = Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/bin/*/x64/makeappx.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$kit) { throw 'Install the Windows 10 or 11 SDK.' }
[xml]$xml = Get-Content "$PSScriptRoot/AppxManifest.xml" -Raw
$identity = $xml.Package.Identity
if (!$TestIdentity) {
    if (!$IdentityName -or !$Publisher -or !$PublisherDisplayName) { throw 'Supply all three Partner Center identity fields or use -TestIdentity for validation only.' }
    $identity.Name = $IdentityName
    $identity.Publisher = $Publisher
    $xml.Package.Properties.PublisherDisplayName = $PublisherDisplayName
}
$identity.Version = "$Version.0"
$identity.ProcessorArchitecture = $Architecture
$work = New-Item -ItemType Directory -Force "$root/artifacts/store/$Architecture"
$stage = New-Item -ItemType Directory "$work/$([guid]::NewGuid())"
$env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:Path"
dotnet publish "$root/src" -c Release -r "win-$Architecture" --self-contained -p:PublishAot=true -p:WithAutomation=false -p:StoreBuild=true -p:DebugType=none "-p:Version=$Version" -o $stage.FullName
# Keep the AOT linker symbols alongside the package, outside its payload.
Get-ChildItem -LiteralPath $stage.FullName -Filter '*.pdb' | Move-Item -Destination $work.FullName -Force
$machine = if ($Architecture -eq 'arm64') { 0xAA64 } else { 0x8664 }
foreach ($name in 'NuGetDesktop.exe','libSkiaSharp.dll','libHarfBuzzSharp.dll','libonigwrap.dll') {
    $file = [IO.File]::ReadAllBytes("$stage/$name")
    if ([BitConverter]::ToUInt16($file, [BitConverter]::ToInt32($file,60)+4) -ne $machine) { throw "Wrong architecture in $name" }
}
$xml.Save("$stage/AppxManifest.xml")
Add-Type -AssemblyName System.Drawing
$null = New-Item -ItemType Directory "$stage/Assets"
$icon = [Drawing.Image]::FromFile("$root/src/Assets/NuGetDesktop.png")
try {
    foreach ($asset in @{StoreLogo=50; Square44x44Logo=44; Square150x150Logo=150}.GetEnumerator()) {
        $bitmap = [Drawing.Bitmap]::new($icon, $asset.Value, $asset.Value)
        try { $bitmap.Save("$stage/Assets/$($asset.Key).png", [Drawing.Imaging.ImageFormat]::Png) }
        finally { $bitmap.Dispose() }
    }
} finally { $icon.Dispose() }
$prefix = if ($TestIdentity) { 'TestOnly' } else { 'NuGetDesktop' }
$out = "$work/$prefix-$Version-$Architecture.msix"
& $kit.FullName pack /o /d $stage.FullName /p $out
& $kit.FullName unpack /o /p $out /d "$stage-unpacked"
if ((Get-FileHash "$stage/NuGetDesktop.exe").Hash -ne (Get-FileHash "$stage-unpacked/NuGetDesktop.exe").Hash) { throw 'MSIX round-trip failed.' }
Write-Host "Unsigned MSIX written to $out"
