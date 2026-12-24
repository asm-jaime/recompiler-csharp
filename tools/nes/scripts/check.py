import argparse
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from edit import copy
from inspect_game import compare
from proof import criteria, verify


def replay(game, record, frames, inputs, rom):
    with tempfile.TemporaryDirectory(dir=record.parent) as temporary:
        tree = Path(temporary) / "game"
        player = Path(temporary) / "player"
        copy(game, tree, [])
        if inputs:
            path = Path(temporary) / "buttons.txt"
            with inputs[1].open(encoding="utf-8-sig") as source, path.open("w", encoding="utf-8") as output:
                for line in source:
                    change = re.fullmatch(r"(\d+)=[a-fA-F0-9]{1,2}(?:,[a-fA-F0-9]{1,2})?", line.strip())
                    if change and int(change[1]) > frames:
                        continue
                    output.write(line)
            inputs = ["--input", path]
        subprocess.run(["dotnet", "build", "Game.csproj", "-c", "Release", "-o", player, "-v:q"],
                       check=True, cwd=tree)
        if (tree / "resources").is_dir():
            shutil.copytree(tree / "resources", player / "resources", dirs_exist_ok=True)
        subprocess.run(["dotnet", player / "Game.dll", tree / "rom.nes", "--record", record,
                        str(frames), "--no-mods", *inputs], check=True, cwd=player)
        if (tree / "rom.nes").read_bytes() != rom:
            raise SystemExit("Test image changed.")
    if (record / "ram.bin").stat().st_size != frames * 2048:
        raise SystemExit("Incomplete replay.")


def test(args):
    game, edit, out = args.game.resolve(), args.edit.resolve(), args.out.resolve()
    if game == edit or args.frames < 1:
        raise SystemExit("Use separate game and edited folders and positive frame count.")
    if out.exists() or any(out.is_relative_to(folder) for folder in (game, edit)):
        raise SystemExit("Choose a new output folder outside both projects.")
    rom = (game / "rom.nes").read_bytes()
    if rom != (edit / "rom.nes").read_bytes():
        raise SystemExit("Different ROMs.")
    path = args.input or game / "gameplay-input.txt"
    inputs = []
    if args.input or path.exists():
        inputs = ["--input", path.resolve(strict=True)]
    print("Dendy", args.frames, *inputs, flush=True)
    out.mkdir(parents=True)
    before, changed, restored = [out / name for name in ("before", "changed", "restored")]
    for source, record in [(game, before), (edit, changed), (game, restored)]:
        replay(source, record, args.frames, inputs, rom)
    compare(argparse.Namespace(original=before, edited=restored, expect="same"))
    print("undo OK. Returned to clean project. Five files identical.")
    verify(args, before, changed)
    if getattr(args, "same", False):
        print("RESULT: unchanged as required. Undo exact.")
        return
    print("RESULT: changed. Undo exact.")
    print(f"Edited copy {edit}. If the checks above match the request, Stop editing and write the")
    print("report: what changed, what stayed the same, and that undo means playing the original game.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for name in ("game", "edit", "out"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--frames", required=True, type=int)
    parser.add_argument("--input", type=Path)
    parser.add_argument("--approve-test", required=True, action="store_true",
                        help="Build and run reviewed projects in fresh folders")
    criteria(parser)
    test(parser.parse_args())
