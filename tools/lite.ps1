#requires -Version 7.4
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a numeric major.minor.patch version.' }
Push-Location (Split-Path $PSScriptRoot)
try {
    $out = "artifacts/win-x64/lite-$Version"
    $zip = "artifacts/win-x64/NuGetDesktop-$Version-win-x64-lite.zip"
    if (Test-Path -LiteralPath $out) { throw 'Use a new version or a clean output directory.' }
    dotnet publish src -c Release -r win-x64 --no-self-contained -p:PublishAot=false -p:WithAutomation=false -p:DebugType=none "-p:Version=$Version" -o $out
    $files = Get-ChildItem -LiteralPath $out -Recurse -File | Where-Object Extension -ne '.pdb'
    $archive = [IO.Compression.ZipFile]::Open((Join-Path $PWD $zip), 'Create')
    try {
        $base = (Resolve-Path $out).Path
        foreach ($file in $files) {
            $name = [IO.Path]::GetRelativePath($base, $file.FullName).Replace('\','/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name) | Out-Null
        }
    } finally { $archive.Dispose() }
    Get-Item $zip | Select-Object Name, Length
} finally { Pop-Location }
