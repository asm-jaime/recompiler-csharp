import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile

from shared_skills import write_shared_skills


root = Path(__file__).resolve().parents[1]
tools = root / "tools/genesis"
top = "genesis-recompiler"


def package_skill(destination):
    with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED) as archive:
        write_shared_skills(archive, top)
        for name in ("VERSION", "scripts/install.py"):
            archive.write(tools / name, f"{top}/tools/genesis/{name}")
        for path in sorted((tools / "guides").glob("*.md")):
            archive.write(path, f"{top}/tools/genesis/guides/{path.name}")
        for kind in ("png", "wav", "z80"):
            path = root / f"resources.howto/howto.genesis-change-{kind}-resource.txt"
            archive.write(path, f"{top}/tools/genesis/guides/howto.change-{kind}-resource.txt")
        for template, implementation in (("sprite-mod", "tests.e2e/genesis/mods/SpriteTint/SpriteColorV1.cs"),
                                         ("controller-mod", "tests.e2e/genesis/mods/Follow/PlayerTwoV1.cs")):
            path = root / implementation
            directory = f"{top}/tools/genesis/templates/{template}"
            archive.write(path, f"{directory}/{path.name}")
            archive.write(tools / "templates/Mod.csproj", f"{directory}/{path.parent.name}.csproj")


def package_cli(destination, runtime, version):
    with tempfile.TemporaryDirectory() as temporary:
        subprocess.run(["dotnet", "publish", root / "src/GenesisRecompiler.Cli", "-c", "Release",
                        "-r", runtime, "--self-contained", "true", "-p:DebugType=None",
                        f"-p:Version={version}", "-o", temporary], check=True)
        directory = Path(temporary)
        with zipfile.ZipFile(destination, "x", zipfile.ZIP_DEFLATED) as archive:
            for path in sorted(directory.rglob("*")):
                if path.is_file():
                    archive.write(path, path.relative_to(directory))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("destination", type=Path)
    parser.add_argument("--tag", help="Require the release tag to match the skill version")
    options = parser.parse_args()
    version = (tools / "VERSION").read_text().strip()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version) or options.tag and options.tag != "v" + version:
        raise SystemExit("Release tag must match tools/genesis/VERSION")
    destination = options.destination.resolve()
    destination.mkdir(parents=True)
    package_skill(destination / "genesis-recompiler-skill.zip")
    for runtime in ("linux-x64", "win-x64"):
        package_cli(destination / f"genesis-recompiler-{runtime}.zip", runtime, version)
    with (destination / "checksums.txt").open("x", encoding="ascii", newline="\n") as output:
        for archive in sorted(destination.glob("*.zip")):
            print(hashlib.sha256(archive.read_bytes()).hexdigest(), archive.name, sep="  ", file=output)


if __name__ == "__main__":
    main()
