"""Validate the six desktop artifacts and prepare the release and distribution pins."""
from hashlib import file_digest
import json
from pathlib import Path
import re
import shutil
import sys


def require(condition, message):
    if not condition:
        raise ValueError(message)


def prepare(incoming, output):
    version = Path("VERSION").read_text().strip()
    require(re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)", version), "Invalid stable version")
    prefix = f"NuGetDesktop-{version}"
    notes = Path(f"releases/{version}.md").read_text(encoding="utf-8").strip()
    require(notes, "Missing release notes")
    output.mkdir()
    files = {}
    for arch in ("arm64", "x64"):
        for os, suffixes in (("linux", (".deb", ".rpm", ".tar.gz")), ("osx", (".dmg",)),
                             ("win", ("-Setup.exe", "-Portable.zip"))):
            rid = f"{os}-{arch}"
            folder = incoming / f"desktop-{rid}"
            names = [f"{prefix}-{rid}{suffix}" for suffix in suffixes]
            if os == "win":
                channel = "win" if arch == "x64" else "win-arm64"
                manifest = f"releases.{channel}.json"
                package = prefix + ("" if arch == "x64" else "-win-arm64") + "-full.nupkg"
                asset, = json.loads((folder / manifest).read_text(encoding="utf-8-sig"))["Assets"]
                require(asset["Type"] == "Full" and asset["Version"] == version
                        and asset["FileName"] == package and asset["Size"] == (folder / package).stat().st_size,
                        f"Invalid {channel} update metadata")
                names.extend([manifest, package])
            for name in names:
                path = folder / name
                require(path.is_file() and path.stat().st_size > 0, f"Missing or empty {name}")
                with path.open("rb") as stream:
                    files[name] = file_digest(stream, "sha256").hexdigest()
                shutil.copyfile(path, output / name)
            if os == "win":
                require(files[package] == asset["SHA256"].lower(), f"Bad {channel} update hash")

    def sums(names):
        return "".join(f"{files[name]}  {name}\n" for name in sorted(names))

    (output / "SHA256SUMS.txt").write_text(sums(files))
    Path("distribution/linux.sha256").write_text(sums(n for n in files if n.endswith((".deb", ".rpm"))))
    cask = Path("Casks/nuget-desktop.rb")
    rb = cask.read_text()
    old = re.search(r'^  version "([0-9.]+)"$', rb, re.M)[1]
    rb = rb.replace(f'version "{old}"', f'version "{version}"')
    for arch, key in (("arm64", "arm"), ("x64", "intel")):
        digest = files[f"{prefix}-osx-{arch}.dmg"]
        rb, count = re.subn(rf'({key}: +")[0-9a-f]{{64}}"', rf'\g<1>{digest}"', rb)
        require(count == 1, f"Missing {key} cask checksum")
    cask.write_text(rb)
    readme = Path("README.md")
    text = readme.read_text(encoding="utf-8")
    start = text.index("| Desktop ")
    end = text.index("### Install with a package manager", start)
    downloads = text[start:end].replace(old, version)
    for name in files:
        if not name.endswith((".json", ".nupkg")):
            require(f"/v{version}/{name}" in downloads, f"Missing download link for {name}")
    readme.write_text(text[:start] + downloads + text[end:], encoding="utf-8")
    Path("release-notes.md").write_text(notes + "\n\n## Downloads\n\n" + downloads.split("\n\n")[0]
        + f"\n\n[SHA-256 checksums](https://github.com/nicocossiom/nuget-desktop/releases/download/v{version}/SHA256SUMS.txt)\n",
        encoding="utf-8")


if __name__ == "__main__":
    prepare(Path(sys.argv[1]), Path(sys.argv[2]))
