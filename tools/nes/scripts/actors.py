import argparse
import re
from collections import defaultdict
from pathlib import Path

from check import replay
from find import offsets, records
from inspect_game import ram_window


def candidates(game, record, first, last, axis):
    ram = ram_window(record, first, last)
    rows = list(records(game, "sprites.tsv"))
    slots = {(int(row["Slot"]), int(row["Buffer"], 16)) for row in rows
             if row["Component"] == axis}
    heights = {(int(row["Slot"]), int(row["Buffer"], 16) // 256): int(row["Buffer"], 16)
               for row in rows if row["Component"] == "Y"}
    pages = {address // 256 for _, address in slots}
    groups = defaultdict(list)
    for row in records(game, "objects.tsv"):
        count = int(row["Entries"])
        if 2 <= count <= 32:
            for base in row["Fields"].split(","):
                if base:
                    for index in range(count):
                        groups[int(base, 16) + index * int(row["Stride"])].append(f"{base}+{index}")
    writers = {int(row["Address"], 16): offsets(row["WritersPRG"]) for row in records(game, "fields.tsv")}
    addresses = [address for address in range(2048) if address // 256 not in pages]
    misses = []
    for slot, buffer in sorted(slots):
        height = heights.get((slot, buffer // 256))
        active = [i for i in range(0, len(ram), 2048) if height is None or ram[i + height] < 239]
        track = bytes(ram[i + buffer] for i in active)
        if len(set(track)) < 3:
            continue
        label = f"slot={slot} {axis} {track[0]}->{track[-1]} {len(track)}/{last-first+1} buffer={buffer:04X}"
        hits = [address for address in addresses if ram[active[0] + address] == track[0]
                and ram[active[-1] + address] == track[-1]
                and all(ram[i + address] == ram[i + buffer] for i in active)]
        if not hits:
            misses.append(f"{label} no exact copy")
        for address in sorted(hits, key=lambda n: n not in groups):
            sites = " ".join(writers.get(address, [])[:8])
            fields = " ".join(dict.fromkeys(groups.get(address, [])))
            yield f"{label} ram {address:04X} group {fields} writers {sites}"
    yield from misses


def summary(lines, axis):
    actors = {}
    for line in lines:
        found = re.match(r"slot=(\d+) \w (\S+) \S+ buffer=\S+ ram (\w+) group (.*?) writers (.*)$", line)
        if found is None:
            continue
        slot, track, address, group, writers = found.groups()
        actor = actors.setdefault(address, dict(track=track, group=group.strip() or "-", writers=writers, slots=[]))
        actor["slots"].append(slot)
    for address, actor in sorted(actors.items()):
        slots = ",".join(dict.fromkeys(actor["slots"]))
        yield (f"ram {address} group {actor['group']} {axis} {actor['track']} sprite slots {slots} "
               f"writers {actor['writers']}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path)
    parser.add_argument("record", type=Path)
    parser.add_argument("first", type=int)
    parser.add_argument("last", type=int)
    parser.add_argument("axis", choices=["X", "Y"])
    parser.add_argument("--start", type=int, default=0)
    parser.add_argument("--approve-test", action="store_true", help="Build reviewed game if record is missing")
    parser.add_argument("--input", type=Path)
    args = parser.parse_args()
    out = args.record.resolve()
    if not 1 <= args.first < args.last:
        parser.error("Use a moving frame range.")
    if not out.exists():
        if not args.approve_test or out.is_relative_to(args.game.resolve()):
            parser.error("Need existing recording or --approve-test and new sibling path.")
        path = args.input or args.game / "gameplay-input.txt"
        inputs = []
        if args.input or path.exists():
            inputs = ["--input", path.resolve(strict=True)]
        out.parent.mkdir(parents=True, exist_ok=True)
        replay(args.game, out, args.last, inputs, (args.game / "rom.nes").read_bytes())
    elif args.input:
        parser.error("Use a new recording for a new input.")
    lines = list(candidates(args.game, out, args.first, args.last, args.axis))
    actors = list(summary(lines, args.axis))
    if actors and args.start == 0:
        print("Actors by RAM address. One line per candidate actor; many sprite slots can draw one actor.")
        print("Pick the lines whose movement matches the request. To change their speed, pass those RAM")
        print("addresses to speed.py. To see what writes one address, run flow.py GAME RAM.")
        for line in actors[:12]:
            print(line)
        print("Details per sprite slot")
    print("Candidates only. Equal on sampled frames (skip OAM Y >= 239). Group = base + entry index.")
    for line in lines[args.start:args.start + 16]:
        print(line)
    if not lines:
        print("No moving slots. Check sprites.tsv and play window.")
    if len(lines) > args.start + 16:
        print("More --start", args.start + 16)


if __name__ == "__main__":
    main()
