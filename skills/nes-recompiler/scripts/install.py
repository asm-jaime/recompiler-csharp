import argparse
import hashlib
from pathlib import Path, PureWindowsPath
import platform
import re
import shutil
import tempfile
from urllib.request import urlopen
import zipfile


def install(target, executable, runtime, version, source):
    if target.exists():
        raise SystemExit(f"Destination already exists: {target}")
    target.parent.mkdir(parents=True, exist_ok=True)
    base = f"https://github.com/asm-jaime/recompiler-csharp/releases/download/v{version}"
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        def fetch(name):
            path = Path(temp, name)
            if source is not None:
                shutil.copyfile(source / name, path)
            else:
                with urlopen(f"{base}/{name}", timeout=120) as response, path.open("wb") as output:
                    shutil.copyfileobj(response, output)
            return path

        name = f"nes-recompiler-{runtime}.zip"
        lines = fetch("checksums.txt").read_text(encoding="ascii").splitlines()
        expected = [pair[0] for pair in map(str.split, lines) if len(pair) == 2 and pair[1] == name]
        archive = fetch(name)
        if expected != [hashlib.sha256(archive.read_bytes()).hexdigest()]:
            raise SystemExit(f"Missing or incorrect SHA-256 for {name}")
        staged = Path(temp, "cli")
        with zipfile.ZipFile(archive) as package:
            for member in package.namelist():
                path = PureWindowsPath(member)
                if path.anchor or ".." in path.parts or ":" in member:
                    raise SystemExit("Invalid archive path")
            prefix = "nes-recompiler/cli/"
            for member in package.infolist():
                if member.filename.startswith(prefix) and not member.is_dir():
                    path = staged / member.filename[len(prefix):]
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(package.read(member))
        if not (staged / executable).is_file() or not (staged / "Templates").is_dir():
            raise SystemExit("Incomplete release archive")
        (staged / executable).chmod(0o755)
        staged.rename(target)


def main():
    parser = argparse.ArgumentParser(description="Locate the CLI or install the matching release.")
    choice = parser.add_mutually_exclusive_group()
    choice.add_argument("--from-dir", type=Path, help="Offline directory with archive and checksums.txt")
    choice.add_argument("--install", action="store_true", help="Download from GitHub Releases")
    parser.add_argument("--destination", type=Path)
    args = parser.parse_args()
    version = (Path(__file__).resolve().parents[1] / "VERSION").read_text().strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise SystemExit("Invalid VERSION")
    runtime = {"Linux": "linux-x64", "Windows": "win-x64"}.get(platform.system())
    if not runtime or platform.machine().lower() not in ("amd64", "x86_64"):
        raise SystemExit("Use Windows x64 or Linux x64")
    executable = "nes-recompile.exe" if runtime == "win-x64" else "nes-recompile"
    default = Path.home() / ".local/share/nes-recompiler" / version / runtime
    target = (args.destination or default).expanduser().resolve()
    if args.from_dir is not None or args.install:
        install(target, executable, runtime, version, args.from_dir)
    print(target / executable)


if __name__ == "__main__":
    main()
