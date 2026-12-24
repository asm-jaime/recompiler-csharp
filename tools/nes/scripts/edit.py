import argparse
from pathlib import Path
import re
import shutil

from inspect_game import rows


def patch(game, edits):
    if not edits:
        return {}
    table = {int(row["PRG"], 16): row for row in rows(game, "tables.tsv")}
    changes = {}
    seen = set()
    for edit in edits:
        if not re.fullmatch(r"[\da-fA-F]+:[\da-fA-F]{2}:[\da-fA-F]{2}", edit):
            raise SystemExit("Use PRG:OLD:NEW in hex. One byte each.")
        offset, old, new = (int(part, 16) for part in edit.split(":"))
        row = table.get(offset)
        if offset in seen or not row or row["AlsoInstructionByte"].lower() != "false":
            raise SystemExit(f"Duplicate, untraced or instruction byte at {offset:05X}.")
        seen.add(offset)
        name = row["Table"]
        if not re.fullmatch(r"Table_[\da-fA-F]+", name):
            raise SystemExit(f"Unknown table {name}.")
        index = offset - int(name[6:], 16)
        pattern = rb"ReadOnlySpan<byte>\s+" + name.encode() + rb"\s*=\s*\[([^]]*)\];"
        hits = []
        for file in (game / "Recompiled/Data").glob("Rom_*.cs"):
            content = changes.get(file)
            if content is None:
                content = file.read_bytes()
            for match in re.finditer(pattern, content):
                hits.append((file, content, match))
        if len(hits) != 1:
            raise SystemExit(f"Expected one generated definition for {name}.")
        file, content, match = hits[0]
        items = list(re.finditer(rb"0x[0-9a-fA-F]{2}\b", match[1]))
        if re.sub(rb"0x[0-9a-fA-F]{2}\b|[\s,]", b"", match[1]):
            raise SystemExit(f"Unsupported initializer in {name}.")
        if not 0 <= index < len(items) or int(items[index][0], 16) != old:
            raise SystemExit(f"Old value mismatch at {offset:05X}.")
        start = match.start(1) + items[index].start()
        changes[file] = content[:start] + f"0x{new:02X}".encode() + content[start + 4:]
        print(edit, name, "readers", row["ReaderPRG"])
    return changes


def copy(game, work, edits, tiles=None):
    if not (game / "Game.csproj").is_file() or not (game / "rom.nes").is_file():
        raise SystemExit("Need Game.csproj and rom.nes.")
    if work.exists() or work.resolve().is_relative_to(game.resolve()):
        raise SystemExit("Choose a new folder outside the game.")
    changes = patch(game, edits)
    if tiles:
        from tiles import changes as tile_changes
        changes.update(tile_changes(game, tiles))
    skip = shutil.ignore_patterns("bin", "obj", ".git", "artifacts", "mods", "mods-disabled", "trusted-mods.txt",
                                 "*.sav", "saves", "command.release.settings", "*.pcm", "ram.bin", "pixels.bin")
    shutil.copytree(game, work, ignore=skip)
    for file, content in changes.items():
        (work / file.relative_to(game)).write_bytes(content)
    print("Private copy", work)


def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    clone = commands.add_parser("copy")
    clone.add_argument("game", type=Path)
    clone.add_argument("work", type=Path)
    clone.add_argument("--table", nargs="+", default=[])
    clone.add_argument("--tiles", type=Path)
    args = parser.parse_args()
    try:
        copy(args.game, args.work, args.table, args.tiles)
    except OSError as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
