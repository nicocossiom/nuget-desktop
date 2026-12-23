#requires -Version 7.4
# Run from the repository root on Windows x64 with the Visual Studio C++ toolchain.
param([ValidateRange(1,20)][int]$Runs=3,[switch]$Online,[switch]$SkipBuild)
$PSNativeCommandUseErrorActionPreference = $true
$ErrorActionPreference='Stop'
if (!$SkipBuild) {
    $env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:Path"
    foreach ($kind in 'jit','native') {
        $native = $kind -eq 'native'
        dotnet publish src -c Release -r win-x64 --self-contained --artifacts-path "artifacts/$kind-exp" "-p:PublishAot=$native" -p:WithAutomation=false -p:StartupProbe=true -o "artifacts/$kind-test"
    }
}
$root = Join-Path $PWD ("artifacts/launch-" + [Guid]::NewGuid().ToString('N'))
$registryResult = Join-Path $PWD 'artifacts/registry-result.txt'
$registry = Start-Process -FilePath "$PWD/artifacts/native-test/NuGetDesktop.exe" -ArgumentList "--registry-probe `"$registryResult`"" -WindowStyle Hidden -PassThru -Wait
Get-Content $registryResult
if ($registry.ExitCode -ne 0) { throw 'Native registry check failed.' }
'Window opened (ms), first row (ms), inspect available (ms), working set (MiB), success'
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
 foreach($kind in @('jit','native')){
 $profile=Join-Path $root "$kind-$i-$Online"
 New-Item -ItemType Directory -Force $profile | Out-Null
 $address=if($Online){'https://api.nuget.org/v3/index.json'}else{$root}
 @{Sources=@(@{Name='Fixture';Address=$address;Enabled=$true});LoadRemoteImages=$false} | ConvertTo-Json -Depth 4 | Set-Content "$profile/preferences.json"
 $proc=Start-Process -FilePath "$PWD/artifacts/$kind-test/NuGetDesktop.exe" -ArgumentList "--startup-probe `"$profile`"" -WindowStyle Hidden -RedirectStandardError "$profile/error.txt" -PassThru
 if (!$proc.WaitForExit(35000)){throw "Timeout $kind"}
 "$kind $($proc.ExitCode)"
 if($proc.ExitCode -ne 0){Get-Content "$profile/error.txt" -First 12} else {Get-Content "$profile/preferences.json.probe"}
 }
}
