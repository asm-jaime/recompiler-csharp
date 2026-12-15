import argparse
import csv
import json
from pathlib import Path


def rows(game, name):
    with (game / name).open(encoding="utf-8-sig", newline="") as source:
        yield from csv.DictReader(source, delimiter="\t")


def ram_at(recording, frame):
    if frame < 1:
        raise SystemExit("Frames start at 1")
    with (recording / "ram.bin").open("rb") as ram:
        ram.seek((frame - 1) * 2048)
        data = ram.read(2048)
        if len(data) != 2048:
            raise SystemExit(f"Missing frame {frame} in {recording}")
        return data


def inspect(args):
    if args.query == "diff":
        original = ram_at(args.original, args.frame)
        edited = ram_at(args.edited, args.frame)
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
    diff = commands.add_parser("diff")
    diff.add_argument("original", type=Path)
    diff.add_argument("edited", type=Path)
    diff.add_argument("frame", type=int)
    print(json.dumps(inspect(parser.parse_args()), indent=2))


if __name__ == "__main__":
    main()
