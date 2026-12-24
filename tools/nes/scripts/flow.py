import argparse
from collections import defaultdict
from pathlib import Path

from find import offsets, records


def register(row):
    mode = row["Mode"]
    if mode in ("ZeroPageX", "ZeroPageY", "AbsoluteX", "AbsoluteY"):
        return mode[-1]
    return ""


def flow(game, address):
    fields = {int(row["Address"], 16): row for row in records(game, "fields.tsv")}
    readers = defaultdict(set)
    for row in records(game, "tables.tsv"):
        for site in offsets(row["ReaderPRG"]):
            readers[site].add(row["Table"])
    methods = defaultdict(list)
    stores = defaultdict(list)
    for row in records(game, "instructions.tsv"):
        key = row["Method"], row["Source"].split(":")[0]
        methods[key].append(row)
        stores[row["PRG"]].append((key, len(methods[key]) - 1))

    def writers(target, depth):
        if target not in fields:
            return
        for prg in offsets(fields[target]["WritersPRG"]):
            for key, index in stores[prg]:
                method = methods[key]
                store = method[index]
                base = int(store["Operand"], 16)
                mask = 255 if store["Mode"].startswith("ZeroPage") else 65535
                step = (target - base) & mask
                axis = register(store)
                prefix = "  " * depth + f"ram {target:04X} <- {prg} {store['Source']}"
                if axis and step < 256:
                    prefix += f" {axis}={step:02X}?"
                inputs = []
                hints = []
                for row in reversed(method[max(0, index - 8):index]):
                    operation = row["Operation"]
                    if operation.startswith(("Jump", "Return", "Branch", "Call")):
                        break
                    offset = row["PRG"]
                    for name in sorted(readers[offset]):
                        hints.append(f"reader {offset} {name}")
                    operand = int(row["Operand"], 16)
                    if row["Mode"] in ("Absolute", "ZeroPage"):
                        source = operand
                    elif axis and register(row) == axis and step < 256:
                        source = operand + step
                        if row["Mode"].startswith("ZeroPage"):
                            source &= 255
                    else:
                        continue
                    if source in fields and source != target and offset in offsets(fields[source]["ReadersPRG"]):
                        inputs.append(source)
                        hints.append(f"{operation} {source:04X}")
                yield prefix + " " + " ".join(hints)
                if not depth:
                    for source in dict.fromkeys(inputs):
                        yield from writers(source, 1)
    yield from writers(address, 0)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path)
    parser.add_argument("ram", type=lambda value: int(value, 16))
    parser.add_argument("--start", type=int, default=0)
    args = parser.parse_args()
    lines = list(dict.fromkeys(flow(args.game, args.ram)))
    print("Candidates. Nearby reads within method. Check live index and writer before editing.")
    if not lines:
        print("No traced writer. Watch live RAM.")
    for line in lines[args.start:args.start + 16]:
        print(line)
    if len(lines) > args.start + 16:
        print("More --start", args.start + 16)
