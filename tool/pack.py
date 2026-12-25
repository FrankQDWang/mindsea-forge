"""Builds the packages for GitHub Releases, one zip per system. Usage: python3 tool/pack.py <output folder>"""
import shutil, subprocess, sys, tempfile, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SYSTEMS = {"osx-arm64": "mac-apple", "osx-x64": "mac-intel", "win-x64": "windows", "linux-x64": "linux"}
SHARED = ["AGENTS.md", "CLAUDE.md", "docs", "sparring", "strong", "works"]


def shared_files():
    for name in SHARED:
        p = ROOT / name
        for f in [p] if p.is_file() else sorted(p.rglob("*")):
            if f.is_file() and f.name != ".DS_Store":
                yield f.relative_to(ROOT).as_posix(), f.read_bytes()
    laws = [(ROOT / "core/docs" / n).read_text(encoding="utf-8") for n in ("laws-0.2-draft.md", "laws-0.1c.md")]
    yield "docs/规则.md", "\n\n---\n\n".join(laws).encode()


def main(out):
    out.mkdir(parents=True, exist_ok=True)
    dotnet = shutil.which("dotnet")
    licenses = [f for f in Path(dotnet).resolve().parent.glob("*.txt") if f.name.lower() in ("license.txt", "thirdpartynotices.txt")]
    if not licenses:
        sys.exit("dotnet's license files were not found next to it, and the packages must carry them")
    for rid, label in SYSTEMS.items():
        with tempfile.TemporaryDirectory() as folder:
            subprocess.run([dotnet, "publish", ROOT / "tool/Forge.csproj", "-c", "Release", "-r", rid, "--self-contained", "-o", folder,
                            "-p:PublishSingleFile=true", "-p:EnableCompressionInSingleFile=true"], check=True)
            program = next(p for p in Path(folder).iterdir() if p.stem == "forge" and p.suffix in ("", ".exe"))
            with zipfile.ZipFile(out / f"mindsea-forge-{label}.zip", "w", zipfile.ZIP_DEFLATED) as z:
                def add(name, data, mode=0o644):
                    info = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
                    info.create_system, info.external_attr, info.compress_type = 3, (0o100000 | mode) << 16, zipfile.ZIP_DEFLATED
                    z.writestr(info, data)
                add(program.name, program.read_bytes(), 0o755)
                for name, data in shared_files():
                    add(name, data)
                for f in licenses:
                    add(f"docs/dotnet-{f.name}", f.read_bytes())
    for z in sorted(out.glob("*.zip")):
        print(f"{z.name} {z.stat().st_size / 1e6:.0f} MB")


main(Path(sys.argv[1]))
