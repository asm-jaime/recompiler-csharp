import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile


root = Path(__file__).resolve().parents[1]
skill = root / "skills/nes-recompiler"


def skill_files():
    files = ["SKILL.md", "VERSION", "agents/openai.yaml", "scripts/install.py", "scripts/inspect_game.py",
             "scripts/make_fixture.py", "scripts/make_motion_fixture.py",
             "scripts/mod.py", "scripts/trial.py", "scripts/actions.py",
             "scripts/find.py", "scripts/actors.py", "scripts/edit.py", "scripts/tiles.py", "scripts/check.py",
             "scripts/proof.py", "scripts/flow.py", "scripts/speed.py",
             "templates/command.release.sh", "templates/Actions.cs"]
    files.extend(path.relative_to(skill) for path in sorted((skill / "references").glob("*.md")))
    for name in ("Decision", "Follow"):
        files.extend([f"templates/{name}/{name}.csproj", f"templates/{name}/GameplayV1.cs"])
    return files


def package_skill(folder):
    with zipfile.ZipFile(folder / "nes-recompiler-skill.zip", "x", zipfile.ZIP_DEFLATED) as archive:
        for file in skill_files():
            archive.write(skill / file, Path(skill.name) / file)


def write_cli(archive, published, prefix):
    for path in sorted(published.rglob("*")):
        if path.is_file():
            archive.write(path, prefix / path.relative_to(published))
    archive.write(root / "NES.md", prefix / "README.md")


def add(archive, name, data, mode=0o644, link=False):
    entry = zipfile.ZipInfo(str(name), date_time=(2026, 1, 1, 0, 0, 0))
    entry.create_system = 3
    entry.compress_type = zipfile.ZIP_DEFLATED
    kind = 0o120000 if link else 0o100000
    entry.external_attr = (kind | mode) << 16
    archive.writestr(entry, data)


def package_kit(folder, runtime, published):
    kit = root / "release/kit"
    top = Path("nes-modkit")
    if runtime == "win-x64":
        values = dict(start="powershell -ExecutionPolicy Bypass -File start.ps1", python="python", asks="",
                      dotnet="%LOCALAPPDATA%\\Microsoft\\dotnet", needs=".NET 10, Python 3 and SDL2")
        script = "start.ps1"
    else:
        values = dict(start="./start.sh", python="python3", asks="It may ask for your password.\n   ",
                      dotnet="~/.dotnet", needs=".NET 10, Python 3 and SDL2")
        script = "start.sh"
    with zipfile.ZipFile(folder / f"nes-modkit-{runtime}.zip", "x", zipfile.ZIP_DEFLATED) as archive:
        for name in ("START.txt", "AGENTS.md"):
            add(archive, top / name, (kit / name).read_text(encoding="utf-8").format(**values))
        if runtime == "win-x64":
            add(archive, top / "CLAUDE.md", "@AGENTS.md\n")
        else:
            add(archive, top / "CLAUDE.md", "AGENTS.md", mode=0o777, link=True)
        add(archive, top / script, (kit / script).read_bytes(), mode=0o755)
        for name in ("tools/kit.py", "rom/PUT-YOUR-NES-FILE-HERE.txt"):
            add(archive, top / name, (kit / name).read_bytes())
        write_cli(archive, published, top / "cli")
        for file in skill_files():
            archive.write(skill / file, top / "skills" / skill.name / file)


def package_cli(folder, runtime):
    with tempfile.TemporaryDirectory() as temporary:
        subprocess.run(["dotnet", "publish", root / "src/NesRecompiler.Cli", "-c", "Release",
                        "-r", runtime, "--self-contained", "true", "-p:DebugType=None",
                        "-o", temporary], check=True)
        published = Path(temporary)
        with zipfile.ZipFile(folder / f"nes-recompiler-{runtime}.zip", "x", zipfile.ZIP_DEFLATED) as archive:
            write_cli(archive, published, Path())
        package_kit(folder, runtime, published)


def main():
    parser = argparse.ArgumentParser(description="Build standalone NES CLI, skill and mod kit archives.")
    parser.add_argument("destination", type=Path)
    parser.add_argument("--tag", help="Check a vX.Y.Z tag against the skill and CLI version")
    args = parser.parse_args()
    version = (skill / "VERSION").read_text().strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version) or args.tag and args.tag != f"v{version}":
        parser.error("Tag must match skills/nes-recompiler/VERSION")
    output = args.destination.resolve()
    if output.exists():
        parser.error(f"Choose a fresh release directory. Already exists: {output}")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as temporary:
        staged = Path(temporary, "packages")
        staged.mkdir()
        for runtime in ("linux-x64", "win-x64"):
            package_cli(staged, runtime)
        package_skill(staged)
        with (staged / "checksums.txt").open("x", encoding="ascii", newline="\n") as sums:
            for path in sorted(staged.glob("*.zip")):
                print(hashlib.sha256(path.read_bytes()).hexdigest(), path.name, sep="  ", file=sums)
        staged.rename(output)


if __name__ == "__main__":
    main()
