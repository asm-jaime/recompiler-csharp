import argparse
from bisect import bisect_left
from pathlib import Path
import re

from inspect_game import compare, ram_window


files = dict(ram="ram.bin", pixels="pixels.bin", frames="frames.log", events="events.log", audio="audio.pcm")


def criteria(parser):
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--same", action="store_true")
    group.add_argument("--change", action="extend", nargs="+", choices=files)
    parser.add_argument("--keep", action="extend", nargs="+", choices=files, default=[])
    parser.add_argument("--ram", action="extend", nargs="+", default=[], metavar="FRAME:ADDR:OLD:NEW")


def verify(args, before, after):
    report = compare(argparse.Namespace(original=before, edited=after, expect="any"))
    print("First difference", report["first"])
    for name in args.change or []:
        if report["first"][files[name]] is None:
            raise SystemExit(f"Missing change in {name}.")
    for name in files if args.same else args.keep:
        if report["first"][files[name]] is not None:
            raise SystemExit(f"Unexpected change in {name}.")
    for item in args.ram:
        if not re.fullmatch(r"\d+:[0-7a-fA-F0-9]{1,4}:[\da-fA-F]{2}:[\da-fA-F]{2}", item):
            raise SystemExit("Use decimal frame and hex address, old byte, new byte.")
        frame, address, old, new = item.split(":")
        frame, address = int(frame), int(address, 16)
        if address > 0x7FF:
            raise SystemExit("Work RAM ends at 07FF.")
        values = [ram_window(path, frame, frame)[address] for path in (before, after)]
        if values != [int(old, 16), int(new, 16)]:
            raise SystemExit(f"Expected {item}. Got {values[0]:02X} -> {values[1]:02X}.")
        print("RAM OK", item)
    print("Selected checks passed.")


def events(args):
    with (args.record / "frames.log").open() as stream:
        ends = [int(line.split()[1]) for line in stream]
    if not 1 <= args.first <= args.last <= len(ends) or args.low > args.high:
        raise SystemExit("Check frame and address range.")
    count = 0
    with (args.record / "events.log").open() as stream:
        for line in stream:
            cycle, kind, address, value = line.split()
            frame = bisect_left(ends, int(cycle)) + 1
            if frame > args.last:
                break
            if frame >= args.first and args.low <= int(address, 16) <= args.high:
                if args.start <= count < args.start + 16:
                    print(frame, cycle, kind, address, value)
                count += 1
    print(count, "events")
    if count > args.start + 16:
        print("More --start", args.start + 16)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    modes = parser.add_subparsers(dest="mode", required=True)
    pair = modes.add_parser("compare")
    pair.add_argument("before", type=Path)
    pair.add_argument("after", type=Path)
    criteria(pair)
    query = modes.add_parser("events")
    query.add_argument("record", type=Path)
    for name in ("first", "last"):
        query.add_argument(name, type=int)
    for name in ("low", "high"):
        query.add_argument(name, type=lambda value: int(value, 16))
    query.add_argument("--start", type=int, default=0)
    args = parser.parse_args()
    if args.mode == "events":
        events(args)
    else:
        verify(args, args.before, args.after)
