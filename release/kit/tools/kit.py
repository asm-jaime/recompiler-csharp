import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import zipfile


kit = Path(__file__).resolve().parents[1]
game = kit / "game"
start = os.environ.get("NES_KIT_START", "./start.sh")


def converter():
    name = "nes-recompile.exe" if os.name == "nt" else "nes-recompile"
    path = kit / "cli" / name
    if os.name != "nt" and not os.access(path, os.X_OK):
        path.chmod(path.stat().st_mode | 0o755)
    return path


def cartridge():
    folder = kit / "rom"
    found = [path for path in sorted(folder.iterdir()) if path.suffix.lower() == ".nes"]
    if len(found) != 1:
        raise SystemExit(f"Put exactly one .nes file in {folder}, then run {start} again. "
                         f"Found {len(found)}.")
    return found[0]


def dotnet():
    if shutil.which("dotnet") is None:
        raise SystemExit(f"The .NET SDK is missing. Run {start} to install it.")


def player(folder):
    return folder / "bin/Release/net10.0/Game.dll"


def build(folder):
    print("Building", folder.name, flush=True)
    result = subprocess.run(["dotnet", "build", folder / "Game.csproj", "-c", "Release", "-v:q", "-nologo"],
                            capture_output=True, text=True)
    if result.returncode:
        raise SystemExit(result.stdout + result.stderr)
    library = kit / "tools/SDL2.dll"
    if os.name == "nt" and library.is_file():
        shutil.copy(library, player(folder).parent / "SDL2.dll")


def guide():
    print()
    print("Ready. Your game is in", game)
    print(f"  Play it:   {start} play")
    print("  Mod it:    open your AI agent in this folder and ask in plain words,")
    print('             for example "Start with 7 lives instead of 5."')
    print("             The agent reads AGENTS.md and uses skills/nes-recompiler.")
    print(f"  Install a tested mod ZIP: {start} install PATH/TO/MOD.zip")


def prepare(args):
    if (game / "Game.csproj").is_file():
        print("The game is already made in", game)
        print("To use another cartridge, delete the game folder and put the new .nes file in rom.")
        guide()
        return
    dotnet()
    image = cartridge()
    partial = kit / "game.partial"
    if partial.exists():
        shutil.rmtree(partial)
    presses = [press for press in args.press.split() if int(press.split("=")[0]) <= args.frames]
    print("Converting", image.name, "to C#. This plays", args.frames, "frames to find the game code.", flush=True)
    subprocess.run([converter(), image, partial, "--trace", str(args.frames), *presses], check=True)
    if not (partial / "rom.nes").is_file():
        shutil.copy(image, partial / "rom.nes")
    lines = ["1=00,00"] + [f"{press},00" for press in args.press.split()]
    (partial / "gameplay-input.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    partial.rename(game)
    build(game)
    guide()


def play(args):
    folder = (args.folder or game).resolve()
    if not (folder / "Game.csproj").is_file():
        raise SystemExit(f"No game in {folder}. Run {start} first.")
    command = ["dotnet", str(player(folder)), str(folder / "rom.nes"), "--play"]
    if args.no_mods:
        command.append("--no-mods")
    if args.dry_run:
        print(" ".join(command))
        return
    dotnet()
    build(folder)
    subprocess.run(command, check=True, cwd=player(folder).parent)


def install(args):
    if not player(game).is_file():
        raise SystemExit(f"No built game. Run {start} first.")
    with zipfile.ZipFile(args.zip) as archive:
        names = archive.namelist()
        libraries = [name for name in names if name.endswith(".dll") and "/" not in name]
        if len(libraries) != 1 or set(names) != {libraries[0], libraries[0][:-4] + ".json"}:
            raise SystemExit("A mod ZIP holds exactly one NAME.dll and its NAME.json.")
        library = archive.read(libraries[0])
        digest = hashlib.sha256(library).hexdigest()
        print("Mod", libraries[0], "SHA-256", digest)
        print("A mod DLL runs with your full permissions. Install only mods you trust,")
        print("for example ones your agent built and tested from source you can read.")
        if not args.yes and input("Install it? [y/N] ").strip().lower() not in ("y", "yes"):
            raise SystemExit("Not installed.")
        mods = player(game).parent / "mods"
        mods.mkdir(exist_ok=True)
        archive.extractall(mods)
    trusted = player(game).parent / "trusted-mods.txt"
    known = set()
    if trusted.is_file():
        known = set(trusted.read_text(encoding="utf-8").split())
    if digest not in known:
        with trusted.open("a", encoding="utf-8") as stream:
            stream.write(digest + "\n")
    name = libraries[0][:-4]
    print(f"Installed {name}. Play: {start} play")
    print(f"Play without mods: {start} play --no-mods")
    print(f"Remove it: move {name}.dll and {name}.json from {mods} to mods-disabled beside it.")


def main():
    parser = argparse.ArgumentParser(description="Make, play and mod an NES game from the cartridge in rom/.")
    parser.add_argument("--frames", type=int, default=1320, help="Frames to play while converting")
    parser.add_argument("--press", default="100=08 110=00",
                        help="Controller changes while converting, FRAME=BUTTONS in hex. 08 is Start")
    commands = parser.add_subparsers(dest="command")
    run = commands.add_parser("play", help="Build and play the game or a changed copy")
    run.add_argument("folder", nargs="?", type=Path)
    run.add_argument("--no-mods", action="store_true")
    run.add_argument("--dry-run", action="store_true", help="Print the command only")
    add = commands.add_parser("install", help="Install a tested mod ZIP into the game")
    add.add_argument("zip", type=Path)
    add.add_argument("--yes", action="store_true", help="Install without asking")
    args = parser.parse_args()
    if args.command == "play":
        play(args)
    elif args.command == "install":
        install(args)
    else:
        prepare(args)


if __name__ == "__main__":
    sys.exit(main())
