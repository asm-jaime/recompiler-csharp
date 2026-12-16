import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import zipfile

from actions import show
from inspect_game import compare, scan


def run(*command):
    subprocess.run(command, check=True)


def package(folder, digest):
    projects = list(folder.glob("*.csproj"))
    if len(projects) != 1:
        raise SystemExit("Expected one mod project.")
    name = projects[0].stem
    artifacts = folder / "artifacts"
    artifacts.mkdir(exist_ok=True)
    path = artifacts / f"{name}.zip"
    with tempfile.TemporaryDirectory(dir=artifacts, prefix="build.") as work:
        run("dotnet", "build", folder / f"{name}.csproj", "-c", "Release", "-warnaserror", "-o", work, "-v", "quiet")
        with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as archive:
            archive.write(Path(work) / f"{name}.dll", f"{name}.dll")
            archive.write(folder / f"{name}.json", f"{name}.json")
    print("package:", path)
    with zipfile.ZipFile(path) as archive:
        if sorted(archive.namelist()) != [name + ".dll", name + ".json"]:
            raise SystemExit("Expected only the DLL and matching JSON.")
        manifest = archive.read(name + ".json")
        profile = json.loads(manifest)["profiles"].get(digest)
        if profile is None:
            raise SystemExit("Profile does not match rom.nes.")
        return name, archive.read(name + ".dll"), manifest, profile


def test(game, mod, out, frames, inputs):
    if out.exists():
        raise SystemExit("Test folder exists. Choose a new path.")
    if out.resolve().is_relative_to(game.resolve()) or out.resolve().is_relative_to(mod.resolve()):
        raise SystemExit("Choose a test folder outside the game and mod.")
    rom = game / "rom.nes"
    digest = hashlib.sha256(rom.read_bytes()).hexdigest()
    out.mkdir(parents=True)
    name, binary, manifest, profile = package(mod, digest)
    shutil.copy(mod / "artifacts" / f"{name}.zip", out / f"{name}.zip")
    source = out / "source"
    source.mkdir()
    for pattern in ("*.cs", "*.json", "*.csproj"):
        for path in mod.glob(pattern):
            shutil.copy(path, source)
    player = out / "player"
    run("dotnet", "build", game / "Game.csproj", "-c", "Release", "-o", player, "-v:q")
    if (game / "resources").is_dir():
        shutil.copytree(game / "resources", player / "resources", dirs_exist_ok=True)
    mods = player / "mods"
    mods.mkdir()
    trust = player / "trusted-mods.txt"
    play = ["dotnet", player / "Game.dll", rom, "--record"]
    before, changed, restored = [out / name for name in ("before", "changed", "restored")]
    run(*play, before, frames, *inputs, "--no-mods")
    dll = mods / (name + ".dll")
    config = mods / (name + ".json")
    dll.write_bytes(binary)
    config.write_bytes(manifest)
    with trust.open("x", encoding="ascii") as approvals:
        print(hashlib.sha256(binary).hexdigest(), file=approvals)
    try:
        if profile.get("target", "").startswith("horizontal-action.") and (game / "choices.tsv").exists():
            show(game, dll, out / "table", profile.get("settings", ""))
        run(*play, changed, frames, *inputs)
    finally:
        trust.unlink()
        dll.unlink()
        config.unlink()
    run(*play, restored, frames, *inputs)
    compare(argparse.Namespace(original=before, edited=restored, expect="same"))
    if hashlib.sha256(rom.read_bytes()).hexdigest() != digest:
        raise SystemExit("Image changed.")
    print("undo OK. Five files identical. Image unchanged.")
    report = compare(argparse.Namespace(original=before, edited=changed, expect="report"))
    if report["equal"]:
        raise SystemExit("RESULT: no effect. The run with the mod is identical to the clean run.\n"
                         "The rule never changed anything on this input. Fix the condition or target,\n"
                         "rebuild the mod and test again with a new test folder.")
    print("First difference (frame, log line or sample)", report["first"])
    rows = scan(argparse.Namespace(original=before, edited=changed, first=1, last=int(frames),
                                   output=out / "changes.json"))
    print(rows["changed"], "RAM addresses. Full list", out / "changes.json")
    print("RAM   first..last   old -> new")
    for row in rows["rows"][:8]:
        print(f"{row['address']}  {row['first']}..{row['last']}  {row['before']:02X} -> {row['after']:02X}")
    frames = [value for value in (report["first"]["ram.bin"], report["first"]["pixels.bin"]) if value is not None]
    first = "unknown"
    if frames:
        first = min(frames)
    print(f"RESULT: changed from frame {first}. Undo exact. ZIP {out / (name + '.zip')}")
    print(f"Tested source saved in {source}")
    print("This trial already installed and played the mod in a separate test copy. No other install is needed.")
    print("Check the change against the request. If it matches, Stop editing mod/ and write the")
    print("report now: ZIP path, what changed, what stayed the same, and how to disable it")
    print("(move the DLL and JSON out of mods/ and restart).")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path)
    parser.add_argument("mod", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("--frames", type=int)
    parser.add_argument("--input", type=Path)
    parser.add_argument("--approve-test", action="store_true", required=True,
                        help="Run reviewed mod code only in a fresh test copy")
    args = parser.parse_args()
    count = args.frames
    if count is None and (args.game / "map.txt").is_file():
        trace = re.search(r"trace of (\d+) frames", (args.game / "map.txt").read_text(encoding="utf-8"))
        if trace:
            count = int(trace.group(1))
    if not count or count < 1:
        parser.error("Supply --frames N.")
    path = args.input or args.game / "gameplay-input.txt"
    inputs = []
    if args.input or path.exists():
        inputs = ["--input", path]
    print("Dendy", count, "frames", *inputs, flush=True)
    test(args.game, args.mod, args.out, str(count), inputs)


if __name__ == "__main__":
    main()
