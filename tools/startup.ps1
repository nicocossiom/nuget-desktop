#requires -Version 7.4
# Run from the repository root on Windows x64 with the Visual Studio C++ toolchain.
param(
    [ValidateRange(1,20)][int]$Runs=3,
    [switch]$Online,
    [switch]$SkipBuild,
    [switch]$Memory,
    [switch]$HardwareAcceleration,
    [ValidateSet('AngleEgl','Wgl','Vulkan')][string]$Gpu,
    [ValidateRange(0,128)][int]$CacheMiB=28,
    [ValidateSet('WinUIComposition','DirectComposition','LowLatencyDxgiSwapChain','RedirectionSurface')][string]$Composition,
    [string]$Adapter
)
if ($Gpu) {
    $HardwareAcceleration = $true
    $Memory = $true
} elseif ($Composition -or $Adapter -or $PSBoundParameters.ContainsKey('CacheMiB')) {
    throw 'Select a renderer with -Gpu to override graphics options.'
}
$probeEnvironment = @{
    NUGET_DESKTOP_MEMORY_PROBE = [int][bool]$Memory
    NUGET_PROBE_GPU = $Gpu
    NUGET_PROBE_CACHE = $CacheMiB
    NUGET_PROBE_COMPOSITION = $Composition
    NUGET_PROBE_ADAPTER = $Adapter
}
$PSNativeCommandUseErrorActionPreference = $true
$ErrorActionPreference='Stop'
$kinds = if ($Memory) { 'native' } else { 'jit','native' }
if (!$SkipBuild) {
    $env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:Path"
    foreach ($kind in $kinds) {
        $native = $kind -eq 'native'
        dotnet publish src -c Release -r win-x64 --self-contained --artifacts-path "artifacts/$kind-exp" "-p:PublishAot=$native" -p:WithAutomation=false -p:StartupProbe=true -o "artifacts/$kind-test"
    }
}
$root = Join-Path $PWD ("artifacts/launch-" + [Guid]::NewGuid().ToString('N'))
if ($Memory) {
    'Phase, working set MiB, private MiB, managed MiB, GC committed MiB, cumulative allocations MiB, gen 2 collections'
} else {
    $registryResult = Join-Path $PWD 'artifacts/registry-result.txt'
    $registry = Start-Process -FilePath "$PWD/artifacts/native-test/NuGetDesktop.exe" -ArgumentList "--registry-probe `"$registryResult`"" -WindowStyle Hidden -PassThru -Wait
    Get-Content $registryResult
    if ($registry.ExitCode -ne 0) { throw 'Native registry check failed.' }
    'Window opened (ms), first row (ms), inspect available (ms), working set (MiB), success'
}
New-Item -ItemType Directory -Force $root | Out-Null
if (!(Test-Path "$root/Fixture.1.0.0.nupkg")) {
 $archive = [IO.Compression.ZipFile]::Open("$root/Fixture.1.0.0.nupkg",'Create')
 foreach($item in @{'Fixture.nuspec'='<package><metadata><id>Fixture</id><version>1.0.0</version><authors>Test</authors><description>Example</description><readme>README.md</readme></metadata></package>'; 'README.md'="# Sample`n`n``````csharp`nvar a = 1;`n``````"}.GetEnumerator()) {
 $writer = [IO.StreamWriter]::new($archive.CreateEntry($item.Key).Open())
 $writer.Write($item.Value)
 $writer.Dispose()
 }
 $archive.Dispose()
}
foreach($i in 1..$Runs) {
 foreach($kind in $kinds){
 $profile=Join-Path $root "$kind-$i-$Online"
 New-Item -ItemType Directory -Force $profile | Out-Null
 $address=if($Online){'https://api.nuget.org/v3/index.json'}else{$root}
 @{Sources=@(@{Name='Fixture';Address=$address;Enabled=$true});LoadRemoteImages=[bool]$Memory;HardwareAcceleration=[bool]$HardwareAcceleration} | ConvertTo-Json -Depth 4 | Set-Content "$profile/preferences.json"
 $proc=Start-Process -FilePath "$PWD/artifacts/$kind-test/NuGetDesktop.exe" -ArgumentList "--startup-probe `"$profile`"" -Environment $probeEnvironment -WindowStyle Hidden -RedirectStandardError "$profile/error.txt" -PassThru
 if (!$proc.WaitForExit(90000)){throw "Timeout $kind"}
 "$kind $($proc.ExitCode)"
 if($proc.ExitCode -ne 0){Get-Content "$profile/error.txt" -First 12} elseif ($Memory) {Get-Content "$profile/preferences.json.memory"} else {Get-Content "$profile/preferences.json.probe"}
 }
}
