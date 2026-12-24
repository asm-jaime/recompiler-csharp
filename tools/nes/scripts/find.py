import argparse
from collections import defaultdict
from pathlib import Path
import re

from inspect_game import rows


table_definition = re.compile(r"ReadOnlySpan<byte>\s+(Table_[\da-fA-F]+)\s*=\s*\[([^]]*)\];")


def records(game, name):
    if (game / name).is_file():
        yield from rows(game, name)


def offsets(value):
    return [s.split(":")[0] for s in value.split(",") if s]


def index(game, key, file):
    groups = defaultdict(list)
    for row in records(game, file):
        groups[row[key]].append(row)
    return groups


def candidates(game, address, cpu):
    token = re.compile(r"case 0x([0-9A-Fa-f]+):.*?RequireMapping\(0x([0-9A-Fa-f]+)[,)]")
    for path in sorted((game / "Recompiled/Unresolved").glob("*.cs")):
        with path.open(encoding="utf-8") as stream:
            for line, text in enumerate(stream, 1):
                match = token.search(text)
                if match and int(match[2], 16) == address and cpu in (None, int(match[1], 16)):
                    yield f"candidate {path.relative_to(game).as_posix()}:{line} {text.strip()[:220]}"


def rule_files(game, detail):
    parts = detail.split(".")
    member = re.compile(r"\b" + re.escape(parts[-1]) + r"\b")
    for file in sorted((game / "Rules").glob("*/*.cs")):
        if file.parent.name != parts[0]:
            continue
        if len(parts) > 2 and file.stem != parts[-2]:
            continue
        for line, text in enumerate(file.read_text(encoding="utf-8").splitlines(), 1):
            if member.search(text):
                yield f"{file.relative_to(game).as_posix()}:{line}"


def values(game, value):
    data = {row["PRG"]: row for row in records(game, "tables.tsv")}
    for file in sorted((game / "Recompiled/Data").glob("Rom_*.cs")):
        content = file.read_text(encoding="utf-8")
        for name, body in table_definition.findall(content):
            for i, item in enumerate(body.split(",")):
                if not item.strip() or int(item, 0) != value:
                    continue
                offset = f"{int(name[6:], 16) + i:05X}"
                row = data.get(offset)
                if row and row["Table"] == name:
                    yield (f"table {offset} {name} value={value:02X} readers={row['ReaderPRG']} "
                           f"also instruction={row['AlsoInstructionByte']}")


def sites(game, kind, value, cpu=None):
    instructions = index(game, "PRG", "instructions.tsv")
    recovery = index(game, "PRG", "recovery.tsv")
    fields = list(records(game, "fields.tsv"))
    tables = list(records(game, "tables.tsv"))

    def site(label, prg):
        for row in instructions.get(prg, []):
            if label == "code" and cpu is not None and int(row["CPU"], 16) != cpu:
                continue
            yield f"{label} PRG={prg} CPU={row['CPU']} {row['Operation']} {row['Mode']} {row['Operand']} {row['Source']}"
        for row in recovery.get(prg, []):
            if label == "code" and cpu is not None and int(row["CPU"], 16) != cpu:
                continue
            if row["Binding"] == "Rule":
                detail = row["Detail"]
                yield f"  {detail} visits={row['Visits']} {' '.join(rule_files(game, detail))}"

    if kind == "sound":
        for prg, group in instructions.items():
            for row in group:
                if row["Operation"].startswith("Store") and ("4000" <= row["Operand"] <= "4013"
                                                             or row["Operand"] in ("4015", "4017")):
                    yield from site("APU base", prg)
        return

    if kind == "button":
        for row in records(game, "input.tsv"):
            if row["Button"].lower() == value.lower():
                yield f"ram {row['Address']} first={row['FirstDifference']} {row.get('TablesOrSprites', '')}"
        return

    number = int(value, 16)
    if kind == "ram":
        address = f"{number:04X}"
        for row in fields:
            if row["Address"] == address:
                yield f"RAM {address} {row.get('Kind', '')} {row.get('Detail', '')}"
                for role in ("Writers", "Readers"):
                    for prg in offsets(row[role + "PRG"]):
                        yield from site(role, prg)
        return

    address = f"{number:05X}"
    if kind == "table":
        for row in tables:
            if row["PRG"] != address:
                continue
            name = row["Table"]
            yield f"{name} PRG={address} also instruction={row['AlsoInstructionByte']}"
            for source in sorted((game / "Recompiled/Data").glob("Rom_*.cs")):
                content = source.read_text(encoding="utf-8")
                for match in table_definition.finditer(content):
                    if match[1] != name:
                        continue
                    line = content.count("\n", 0, match.start()) + 1
                    items = match[2].split(",")
                    position = number - int(name[6:], 16)
                    location = f"{source.relative_to(game).as_posix()}:{line}"
                    if 0 <= position < len(items) and items[position].strip():
                        location += f" value={int(items[position], 0):02X}"
                    yield location
            for prg in offsets(row["ReaderPRG"]):
                yield from site("reader", prg)
        return

    yield from site("code", address)
    if address not in instructions or cpu is not None:
        yield from candidates(game, number, cpu)
    for role in ("Writers", "Readers"):
        matches = [f["Address"] for f in fields if address in offsets(f[role + "PRG"])]
        if matches:
            yield f"{role} RAM " + " ".join(matches[:16])
    for row in records(game, "transfers.tsv"):
        if row["TargetPRG"] == address:
            yield from site("from", row["SourcePRG"])
        if row["SourcePRG"] == address:
            yield from site("to", row["TargetPRG"])
    found = defaultdict(list)
    for row in tables:
        if address in offsets(row["ReaderPRG"]):
            found[row["Table"]].append(row["PRG"])
    for name, hits in found.items():
        yield f"reads {name} table {hits[0]} ({len(hits)} rows)"


def art(game, kind, value):
    if kind == "slot":
        for row in records(game, "sprites.tsv"):
            if row["Slot"] == value:
                yield f"{row['Component']} ram {row['Source']} -> {row['Buffer']} upload {row['UploadPRG']}"
    if kind == "tile":
        match = re.fullmatch(r"chr-(\d+)\+([0-9a-fA-F]+)", value)
        if not match:
            raise ValueError("Use Source from uses.tsv, e.g. chr-006+010")
        tile = int(match[2], 16) // 16
        yield f"resources/graphics/{{sprites,backgrounds,shared}}/chr-{match[1]}.png x,y={tile % 8 * 8},{tile // 8 * 8}"
    uses = defaultdict(list)
    for row in records(game, "resources/graphics/uses.tsv"):
        if kind == "slot" and row["Object"] != value:
            continue
        if kind == "tile" and row["Source"].lower() != value.lower():
            continue
        uses[row["Source"], row["Layer"], row["Object"]].append(row)
    for (source, layer, slot), group in uses.items():
        first = group[0]
        yield (f"{source} {layer} slot={slot} frames={first['Frame']}..{group[-1]['Frame']} "
               f"firstXY={first['X']},{first['Y']} samples={len(group)}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path)
    parser.add_argument("topic", nargs="?", choices=["ram", "code", "table", "value", "button", "sound", "slot", "tile"])
    parser.add_argument("value", nargs="?")
    parser.add_argument("--start", type=int, default=0)
    parser.add_argument("--cpu", type=lambda value: int(value, 16))
    args = parser.parse_args()
    if not args.game.is_dir() or args.start < 0:
        parser.error("Check game folder and --start.")
    if not args.topic:
        for path in ("map.txt", "editing.txt", "Rules/README.txt", "Contracts/README.txt", "gameplay-mods.txt",
                     "Recompiled/Data", "resources/index.html", "resources/graphics/uses.tsv", "Facts"):
            if (args.game / path).exists():
                print(path)
        print(" ".join(sorted(p.name for p in args.game.glob("*.tsv"))))
        print("ram HEX | code PRG | table PRG | value HEX | button NAME | sound | slot N | tile SOURCE")
        return
    if args.topic != "sound" and args.value is None:
        parser.error("Missing query value.")
    if args.cpu is not None and args.topic != "code":
        parser.error("--cpu needs code PRG.")
    try:
        if args.topic in ("slot", "tile"):
            results = art(args.game, args.topic, args.value)
        elif args.topic == "value":
            results = values(args.game, int(args.value, 16))
        else:
            results = sites(args.game, args.topic, args.value, args.cpu)
        lines = list(dict.fromkeys(results))
    except (ValueError, OSError) as error:
        parser.error(str(error))
    if not lines:
        print("No match. Check trace, input and units.")
    for line in lines[args.start:args.start + 16]:
        print(line)
    if len(lines) > args.start + 16:
        print(f"{len(lines)} rows. More --start {args.start + 16}")


if __name__ == "__main__":
    main()
