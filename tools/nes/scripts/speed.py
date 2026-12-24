import argparse
from contextlib import redirect_stdout
import csv
import io
import re
import shutil
import subprocess
import time
from pathlib import Path

from actors import candidates, summary
from edit import copy, patch
from find import table_definition
from flow import flow
from inspect_game import rows


columns = ["Edit", "Table", "Verdict", "Speed", "KeepFrames", "OtherActors", "OtherBytes"]
order = ["faster", "partly faster", "other change", "no effect", "partly slower", "slower"]


def signed(value):
    if value >= 128:
        return value - 256
    return value


def variants(value):
    number = signed(value)
    if number == 0:
        return None, None
    doubled = max(-128, min(127, number * 2)) & 255
    halved = int(number / 2) & 255
    if doubled == value:
        doubled = None
    if halved in (value, doubled):
        halved = None
    return doubled, halved


def definitions(game):
    values = {}
    for file in sorted((game / "Recompiled/Data").glob("Rom_*.cs")):
        for name, body in table_definition.findall(file.read_text(encoding="utf-8")):
            values[name] = [int(item, 0) for item in body.split(",") if item.strip()]
    return values


def edits(game, targets):
    names = set()
    for target in targets:
        for line in flow(game, target):
            names.update(re.findall(r"Table_[\da-fA-F]+", line))
    values = definitions(game)
    doubles, halves = [], []
    for row in rows(game, "tables.tsv"):
        name = row["Table"]
        if name not in names or name not in values or row["AlsoInstructionByte"].lower() != "false":
            continue
        position = int(row["PRG"], 16) - int(name[6:], 16)
        if 0 <= position < len(values[name]):
            old = values[name][position]
            for new, found in zip(variants(old), (doubles, halves)):
                if new is not None:
                    found.append((f"{row['PRG']}:{old:02X}:{new:02X}", name))
    return doubles + halves


def build(work, player):
    result = subprocess.run(["dotnet", "build", "Game.csproj", "-c", "Release", "-o", player, "-v:q", "-nologo"],
                            cwd=work, capture_output=True, text=True)
    if result.returncode:
        raise SystemExit(result.stdout + result.stderr)


def record(work, player, out, frames, buttons):
    if out.exists():
        shutil.rmtree(out)
    result = subprocess.run(["dotnet", player / "Game.dll", work / "rom.nes", "--record", out, str(frames),
                             "--no-mods", *buttons], cwd=player, capture_output=True, text=True)
    if result.returncode or (out / "ram.bin").stat().st_size != frames * 2048:
        raise SystemExit(result.stdout + result.stderr)
    return (out / "ram.bin").read_bytes()


def speed(ram, address, first):
    values = ram[address::2048][first - 1:]
    moving = [index for index, (old, new) in enumerate(zip(values, values[1:]))
              if 0 < abs(signed((new - old) & 255)) <= 32]
    if not moving:
        return 0.0
    distance = sum(abs(signed((values[index + 1] - values[index]) & 255)) for index in moving)
    return distance / (moving[-1] - moving[0] + 1)


def actors(game, record_path, first, last):
    found = set()
    for axis in ("X", "Y"):
        for line in summary(list(candidates(game, record_path, first, last, axis)), axis):
            found.add(int(line.split()[1], 16))
    return found


def measure(before, after, targets, keep, others, first):
    ratios = []
    for target in targets:
        old = speed(before, target, first)
        new = speed(after, target, first)
        if old:
            ratios.append(new / old)
        elif new:
            ratios.append(9.99)
        else:
            ratios.append(1.0)
    keep_frames = sum(1 for frame in range(len(before) // 2048)
                      if any(before[frame * 2048 + address] != after[frame * 2048 + address] for address in keep))
    changed = {address for address in range(2048) if address not in targets
               and not 0x100 <= address < 0x300 and before[address::2048] != after[address::2048]}
    if before == after:
        verdict = "no effect"
    elif all(ratio >= 1.1 for ratio in ratios):
        verdict = "faster"
    elif all(ratio <= 0.9 for ratio in ratios):
        verdict = "slower"
    elif any(ratio >= 1.1 for ratio in ratios):
        verdict = "partly faster"
    elif any(ratio <= 0.9 for ratio in ratios):
        verdict = "partly slower"
    else:
        verdict = "other change"
    return dict(Verdict=verdict, Speed=",".join(f"{ratio:.2f}" for ratio in ratios), KeepFrames=str(keep_frames),
                OtherActors=",".join(f"{address:04X}" for address in sorted(others & changed)) or "-",
                OtherBytes=str(len(changed)))


def rank(row, faster):
    position = order.index(row["Verdict"])
    ratio = min(float(item) for item in row["Speed"].split(","))
    if not faster:
        position = len(order) - 1 - position
        ratio = -max(float(item) for item in row["Speed"].split(","))
    return (row["KeepFrames"] != "0", position, row["OtherActors"] != "-",
            len(row["OtherActors"].split(",")), int(row["OtherBytes"]), -ratio)


def describe(row):
    text = f"{row['Edit']} {row['Table']} {row['Verdict']} speed x{row['Speed']}"
    if row["KeepFrames"] != "0":
        text += f" keep changed on {row['KeepFrames']} frames ({row['Keep']})"
    text += f" other actors {row['OtherActors']} other RAM bytes {row['OtherBytes']}"
    return text


def main():
    parser = argparse.ArgumentParser(description="Try each table byte that feeds an actor's position "
                                     "in a private copy and measure the actor's speed.")
    parser.add_argument("game", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("ram", nargs="+", type=lambda value: int(value, 16),
                        help="RAM positions of the actors to change, from actors.py")
    goal = parser.add_mutually_exclusive_group(required=True)
    goal.add_argument("--faster", action="store_true")
    goal.add_argument("--slower", action="store_true")
    parser.add_argument("--keep", nargs="+", default=[], type=lambda value: int(value, 16),
                        help="RAM bytes that must stay identical on every frame, such as the player position")
    parser.add_argument("--frames", required=True, type=int)
    parser.add_argument("--first", type=int, default=1, help="First frame to measure")
    parser.add_argument("--input", type=Path)
    parser.add_argument("--budget", type=float, default=75, help="Seconds before stopping to resume later")
    parser.add_argument("--approve-test", required=True, action="store_true",
                        help="Build and run the reviewed game in a private copy")
    args = parser.parse_args()
    game, out = args.game.resolve(), args.out.resolve()
    if out.is_relative_to(game):
        parser.error("Choose an output folder outside the game.")
    if not 1 <= args.first < args.frames:
        parser.error("Use --first below --frames.")
    path = args.input or game / "gameplay-input.txt"
    buttons = []
    if args.input or path.exists():
        buttons = ["--input", path.resolve(strict=True)]
    signature = " ".join([str(game), *(f"{target:04X}" for target in args.ram), "faster" if args.faster else "slower",
                          "keep", *(f"{address:04X}" for address in args.keep), str(args.frames),
                          str(args.first), *map(str, buttons)])
    started = time.monotonic()
    work, player, results = out / "work", out / "player", out / "results.tsv"
    if out.exists():
        if not (out / "command.txt").is_file() or (out / "command.txt").read_text() != signature:
            parser.error(f"{out} holds a different search. Use a new folder such as {out}2.")
    else:
        out.mkdir(parents=True)
        (out / "command.txt").write_text(signature)
    if not work.exists():
        with redirect_stdout(io.StringIO()):
            copy(game, work, [])
    original = {file: file.read_bytes() for file in (work / "Recompiled/Data").glob("Rom_*.cs")}
    if not (player / "Game.dll").exists():
        build(work, player)
        if (work / "resources").is_dir():
            shutil.copytree(work / "resources", player / "resources", dirs_exist_ok=True)
    before = record(work, player, out / "before", args.frames, buttons)
    others = actors(game, out / "before", args.first, args.frames) - set(args.ram)
    done = {}
    if results.exists():
        with results.open(encoding="utf-8") as stream:
            done = {row["Edit"]: row for row in csv.DictReader(stream, delimiter="\t")}
    todo = [item for item in edits(game, args.ram) if item[0] not in done]
    measured = 0
    for edit, table in todo:
        if time.monotonic() - started > args.budget:
            break
        with redirect_stdout(io.StringIO()):
            changes = patch(game, [edit])
        for file, content in original.items():
            if file.read_bytes() != changes.get(game / file.relative_to(work), content):
                file.write_bytes(changes.get(game / file.relative_to(work), content))
        build(work, player)
        after = record(work, player, out / "after", args.frames, buttons)
        row = dict(Edit=edit, Table=table, **measure(before, after, args.ram, args.keep, others, args.first))
        new = not results.exists()
        with results.open("a", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, columns, delimiter="\t", lineterminator="\n")
            if new:
                writer.writeheader()
            writer.writerow(row)
        done[edit] = row
        measured += 1
    for file, content in original.items():
        file.write_bytes(content)
    shutil.rmtree(out / "after", ignore_errors=True)
    remaining = len(todo) - measured
    print(f"Measured {measured} new, {len(done)} total table edits for RAM",
          " ".join(f"{target:04X}" for target in args.ram), f"frames {args.first}-{args.frames}.")
    keep_text = " ".join(f"{address:04X}" for address in args.keep) or "none"
    ranked = sorted(done.values(), key=lambda row: rank(row, args.faster))
    print("Edit PRG:OLD:NEW, table, verdict, speed ratio per RAM (1.00 = unchanged), keep check, other changes")
    for row in ranked[:12]:
        print(describe(dict(row, Keep=keep_text)))
    if remaining:
        print(f"Not finished: {remaining} edits left. Run the same command again to continue.")
        return
    goal_word = "faster" if args.faster else "slower"
    best = [row for row in ranked if row["Verdict"] == goal_word and row["KeepFrames"] == "0"]
    if not best:
        print(f"No single table byte made every requested actor {goal_word} without changing the keep bytes.")
        print("Try fewer RAM addresses, a different frame window, or follow investigate.md.")
        return
    row = best[0]
    print(f"Best {row['Edit']} {row['Table']} speed x{row['Speed']} other actors {row['OtherActors']}")
    name = "faster" if args.faster else "slower"
    print("Next: make the private copy with this one edit and test it against the clean game.")
    print(f"  python3 TOOLS/scripts/edit.py copy {args.game} mod/{name} --table {row['Edit']}")
    print(f"  python3 TOOLS/scripts/check.py {args.game} mod/{name} scratch/check --frames {args.frames} "
          "--change ram pixels --approve-test")


if __name__ == "__main__":
    main()
