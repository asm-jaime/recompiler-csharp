import argparse
import csv
import json
from itertools import zip_longest
import os
from pathlib import Path
import shutil


def find_dotnet():
    if shutil.which("dotnet"):
        return
    name = "dotnet.exe" if os.name == "nt" else "dotnet"
    folders = [Path.home() / ".dotnet"]
    if os.environ.get("LOCALAPPDATA"):
        folders.append(Path(os.environ["LOCALAPPDATA"]) / "Microsoft/dotnet")
    for folder in folders:
        if (folder / name).is_file():
            os.environ["PATH"] = str(folder) + os.pathsep + os.environ.get("PATH", "")
            os.environ["DOTNET_ROOT"] = str(folder)
            return


find_dotnet()


def rows(game, name):
    with (game / name).open(encoding="utf-8-sig", newline="") as source:
        yield from csv.DictReader(source, delimiter="\t")


def ram_window(recording, first, last):
    if first < 1 or last < first:
        raise SystemExit("Use a frame range with 1 <= FIRST <= LAST")
    with (recording / "ram.bin").open("rb") as ram:
        ram.seek((first - 1) * 2048)
        data = ram.read((last - first + 1) * 2048)
        if len(data) != (last - first + 1) * 2048:
            raise SystemExit(f"Missing frame {first + len(data) // 2048} in {recording}")
        return data


def scan(args):
    before = ram_window(args.original, args.first, args.last)
    after = ram_window(args.edited, args.first, args.last)
    changed = []
    previous = {}
    for address in range(2048):
        a, b = before[address::2048], after[address::2048]
        if a == b:
            continue
        differences = [i for i, pair in enumerate(zip(a, b)) if pair[0] != pair[1]]
        first = differences[0]
        row = dict(address=f"{address:04X}", first=args.first + first, last=args.first + differences[-1],
                   frames=len(differences), before=a[first], after=b[first])
        changed.append(row)
        if len(a) >= 3 and a[:-1] != b[:-1]:
            previous.setdefault((a[:-1], b[:-1]), []).append(row["address"])
    for row in changed:
        address = int(row["address"], 16)
        key = (before[2048 + address::2048], after[2048 + address::2048])
        matches = [name for name in previous.get(key, []) if name != row["address"]]
        if matches:
            row["matches_previous"] = matches[:5]
    changed.sort(key=lambda row: row["first"])
    result = dict(changed=len(changed), rows=changed)
    if args.output:
        with args.output.open("x", encoding="utf-8") as output:
            json.dump(result, output, indent=2)
    if len(changed) > 20:
        result["rows"] = changed[:20]
        result["next"] = "Narrow FIRST LAST or use --output FILE for all rows."
    if not changed:
        result["next"] = "No RAM change. Check the input, frame range, installed profile and hook."
    return result


def first_difference(left, right, size):
    if size is None:
        for line, pair in enumerate(zip_longest(left, right), 1):
            if pair[0] != pair[1]:
                return line
        return None
    offset = 0
    while True:
        a, b = left.read(65536), right.read(65536)
        if a != b:
            first = next(i for i, pair in enumerate(zip_longest(a, b)) if pair[0] != pair[1])
            return (offset + first) // size + 1
        if not a:
            return None
        offset += len(a)


def compare(args):
    first = {}
    for name, size in [("ram.bin", 2048), ("pixels.bin", 256 * 240), ("frames.log", None),
                       ("events.log", None), ("audio.pcm", 2)]:
        with (args.original / name).open("rb") as left, (args.edited / name).open("rb") as right:
            first[name] = first_difference(left, right, size)
    equal = all(value is None for value in first.values())
    if args.expect == "same" and not equal:
        raise SystemExit(f"Recordings differ. First differences {json.dumps(first)}")
    if args.expect == "changed" and equal:
        raise SystemExit("Recordings are identical. No effect demonstrated.")
    return dict(equal=equal, first=first)


def inspect(args):
    if args.query == "scan":
        return scan(args)
    if args.query == "compare":
        return compare(args)
    if args.query == "diff":
        original = ram_window(args.original, args.frame, args.frame)
        edited = ram_window(args.edited, args.frame, args.frame)
        return {f"{i:04X}": [a, b] for i, (a, b) in enumerate(zip(original, edited)) if a != b}
    address = int(args.address, 16)
    instructions = rows(args.game, "instructions.tsv")
    if args.query == "ram":
        if not 0 <= address <= 0x7ff:
            raise SystemExit("Use a CPU work RAM address in 0000..07FF")
        if (args.game / "fields.tsv").exists():
            fields = list(rows(args.game, "fields.tsv"))
            if fields:
                sites = {item.split(":")[0] for field in fields if int(field["Address"], 16) == address
                         for column in ("WritersPRG", "ReadersPRG") for item in field[column].split(",") if item}
                return [row for row in instructions if row["PRG"] in sites]
        return [row for row in instructions if row["Mode"] in ("ZeroPage", "Absolute")
                and int(row["Operand"], 16) < 0x2000 and int(row["Operand"], 16) % 2048 == address
                and not row["Operation"].startswith("Jump")]
    return {
        "instructions": [row for row in instructions if int(row["PRG"], 16) == address],
        "tables": [row for row in rows(args.game, "tables.tsv") if int(row["PRG"], 16) == address],
        "transfers": [row for row in rows(args.game, "transfers.tsv")
                      if address in (int(row["SourcePRG"], 16), int(row["TargetPRG"], 16))]
    }


def main():
    parser = argparse.ArgumentParser(description="Look up NES trace maps and compare recorded RAM.")
    commands = parser.add_subparsers(dest="query", required=True)
    for name in ("ram", "prg"):
        command = commands.add_parser(name)
        command.add_argument("game", type=Path)
        command.add_argument("address", help="Hexadecimal address or offset")
    recordings = argparse.ArgumentParser(add_help=False)
    recordings.add_argument("original", type=Path)
    recordings.add_argument("edited", type=Path)
    commands.add_parser("diff", parents=[recordings]).add_argument("frame", type=int)
    window = commands.add_parser("scan", parents=[recordings], help="Changed RAM addresses in an inclusive frame range")
    window.add_argument("first", type=int)
    window.add_argument("last", type=int)
    window.add_argument("--output", type=Path, help="Save all matches to a new JSON file")
    check = commands.add_parser("compare", parents=[recordings], help="First different frame, log line or audio sample")
    check.add_argument("--expect", choices=["same", "changed"])
    try:
        print(json.dumps(inspect(parser.parse_args()), indent=2))
    except OSError as error:
        raise SystemExit(str(error)) from error


if __name__ == "__main__":
    main()
