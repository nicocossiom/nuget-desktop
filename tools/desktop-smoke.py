"""Exercise a native desktop build with a disposable local feed."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

app = Path(sys.argv[1]).resolve()
output = Path(sys.argv[2]).resolve()
with tempfile.TemporaryDirectory() as folder:
    root = Path(folder)
    feed = root / "Samples"
    feed.mkdir()
    with zipfile.ZipFile(feed / "Example.Logging.1.0.0.nupkg", "w") as archive:
        archive.writestr("Example.Logging.nuspec", """<package><metadata>
          <id>Example.Logging</id><version>1.0.0</version><authors>Example</authors>
          <description>Structured logging for desktop applications.</description>
          <readme>README.md</readme><tags>logging desktop diagnostics</tags>
          <license type="expression">MIT</license></metadata></package>""")
        archive.writestr("README.md", "# Example.Logging\n\nLog application events with **structured properties**.\n\n## Quick start\n\n```csharp\nLog.Info(\"Application started\");\n```")
        archive.writestr("lib/net8.0/Example.Logging.xml", "<doc/>")
    (root / "preferences.json").write_text(json.dumps({
        "Sources": [{"Name": "Samples", "Address": str(feed), "Enabled": True}],
        "Theme": "dark", "LoadRemoteImages": False,
    }), encoding="utf-8")
    if app.suffix == ".app":
        command = ["open", "-n", "-W", "-a", app, "--env", f"NUGET_SCREENSHOTS={output}", "--args"]
    else:
        command = [app]
    subprocess.run([*command, "--startup-probe", root], timeout=75, check=True,
                   env={**os.environ, "NUGET_SCREENSHOTS": str(output)})
    for name in ("browse", "package", "inspect", "inspect-repeat"):
        if (output / (name + ".png")).stat().st_size < 4096:
            raise RuntimeError(f"Empty capture: {name}")
