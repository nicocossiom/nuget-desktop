#!/usr/bin/env bash
# Run from a Linux checkout or a Windows checkout mounted in WSL.
set -euo pipefail
cd "$(dirname "$0")/.."
work=${PROBE_DIR:-$(mktemp -d)}
mkdir -p "$work"
work=$(realpath "$work")
echo "Probe outputs: $work"
if [[ ${SKIP_BUILD:-0} != 1 ]]; then
    mkdir -p "$work/source"
    tar --exclude=bin --exclude=obj -cf - src inspection markdown tools/bundle-verifier.sh LICENSE NOTICE.txt global.json | tar -xf - -C "$work/source"
    cd "$work/source"
    for mode in jit native; do
        aot=false
        if [[ $mode == native ]]; then aot=true; fi
        dotnet publish src -c Release -r linux-x64 --self-contained --artifacts-path "$work/build-$mode" \
            -p:PublishAot="$aot" -p:WithAutomation=false -p:StartupProbe=true -o "$work/$mode"
    done
fi
cd "$work"
./native/NuGetDesktop --registry-probe "$work/registry-result.txt"
cat "$work/registry-result.txt"
echo
python3 - <<'PY'
import json, os, pathlib, subprocess, statistics, tempfile, zipfile

root = pathlib.Path(tempfile.mkdtemp(dir=".")).resolve()
with zipfile.ZipFile(root / "Fixture.1.0.0.nupkg", "w") as archive:
    archive.writestr("Fixture.nuspec", "<package><metadata><id>Fixture</id><version>1.0.0</version><authors>Test</authors><description>Example</description><readme>README.md</readme></metadata></package>")
    archive.writestr("README.md", "# Sample\n\n```csharp\nvar a = 1;\n```")
address = "https://api.nuget.org/v3/index.json" if os.getenv("ONLINE") == "1" else str(root)
results = {"jit": [], "native": []}
print("Opened ms | First row ms | Inspect available ms | Working set MiB | Success", flush=True)
for index in range(int(os.getenv("RUNS", "3"))):
    for mode in (list(results) if index % 2 == 0 else list(reversed(results))):
        profile = root / f"{mode}-{index}"
        profile.mkdir()
        (profile / "preferences.json").write_text(json.dumps({
            "Sources": [{"Name": "Fixture", "Address": address, "Enabled": True}],
            "LoadRemoteImages": False}))
        subprocess.run([f"./{mode}/NuGetDesktop", "--startup-probe", profile], check=True, timeout=45)
        row = (profile / "preferences.json.probe").read_text().split()
        print(mode, *row, flush=True)
        if row[-1] != "True":
            raise RuntimeError(f"Package details unavailable. Check {profile}")
        results[mode].append(list(map(float, row[:-1])))
for mode, rows in results.items():
    size = sum(p.stat().st_size for p in pathlib.Path(mode).rglob("*")
               if p.is_file() and p.suffix not in {".pdb", ".dbg"})
    print(mode, "medians", *map(statistics.median, zip(*rows)), f"payload {size/2**20:.1f} MiB")
PY
