"""Build one contact sheet per page and compare only like-for-like runners."""
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw, ImageFont

gallery = Path("gallery")
gallery.mkdir(exist_ok=True)
platforms = {"win-x64": "Windows", "linux-x64": "Linux", "osx-arm64": "macOS"}
font = ImageFont.load_default(size=24)
def load_screen(path):
    # Older captures omitted the dark window layer under translucent content.
    with Image.open(path) as source:
        background = Image.new("RGBA", source.size, (37, 37, 38, 255))
        background.alpha_composite(source.convert("RGBA"))
        return background.convert("RGB")


failures = []
print("## Native desktop captures\n")
print("Download desktop-gallery to compare Windows, Linux and macOS side by side.\n")
if not Path("baseline").exists():
    print("No previous main captures available. Checking repeatability only.\n")
print("| Page | Platform | Changed pixels |\n|---|---|---|")
for page in ("browse", "package", "inspect"):
    sheet = Image.new("RGB", (3600, 800), "#171717")
    for col, (rid, label) in enumerate(platforms.items()):
        relative = Path("screens-" + rid) / (page + ".png")
        image = load_screen("current" / relative)
        if image.convert("L").entropy() < 0.1:
            failures.append(f"{label} {page} looks blank")
        x = col * 1200 + 10
        ImageDraw.Draw(sheet).text((x, 12), label, font=font)
        preview = image.copy()
        preview.thumbnail((1180, 740))
        sheet.paste(preview, (x, 52))
        checks = []
        if page == "inspect":
            checks.append(("repeat", Path("current") / relative.with_name("inspect-repeat.png"), 0.001))
        if Path("baseline").exists():
            checks.append(("baseline", Path("baseline") / relative, 0.01))
        for kind, path, limit in checks:
            old = load_screen(path)
            if old.size != image.size:
                failures.append(f"{label} {page} dimensions changed")
                continue
            diff = ImageChops.difference(old, image)
            r, g, b = diff.split()
            mask = ImageChops.lighter(ImageChops.lighter(r, g), b).point(lambda n: 255 if n > 24 else 0)
            changed = mask.histogram()[255] / (image.width * image.height)
            print(f"| {page} ({kind}) | {label} | {changed:.3%} |")
            if changed:
                mask.save(gallery / f"{page}-{rid}-{kind}-diff.png")
            if changed > limit:
                message = f"{label} {page} changed by {changed:.2%}"
                if kind == "repeat":
                    failures.append(message)
                else:
                    print(f"\n**Review** {message}\n")
    sheet.save(gallery / (page + ".png"))
if failures:
    raise SystemExit("\n".join(failures))
