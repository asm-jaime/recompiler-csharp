import sys
from itertools import zip_longest
from pathlib import Path

reference, generated = map(Path, sys.argv[1:3])
frames = int(sys.argv[3])
if frames < 1:
    raise SystemExit("Expected a positive frame count")


def compare_frames(name, size):
    with (reference / name).open("rb") as expected, (generated / name).open("rb") as actual:
        for frame in range(1, frames + 1):
            left = expected.read(size)
            right = actual.read(size)
            if len(left) != size or len(right) != size:
                raise SystemExit(f"{name} truncated at frame {frame}")
            if left != right:
                offset = next(i for i in range(size) if left[i] != right[i])
                position = f"RAM ${offset:04X}"
                if name == "pixels.bin":
                    position = f"pixel ({offset % 256}, {offset // 256})"
                raise SystemExit(f"frame {frame} {position} expected {left[offset]:02X}, got {right[offset]:02X}")
        if expected.read(1) or actual.read(1):
            raise SystemExit(f"{name} extends beyond {frames} frames")
    print(f"{name} matched all {frames} frames")


compare_frames("ram.bin", 2048)
compare_frames("pixels.bin", 256 * 240)
events = 0
dma_writes = 0
remaining = 0
with (reference / "events.log").open() as expected, (generated / "events.log").open() as actual:
    for events, (left, right) in enumerate(zip_longest(expected, actual), 1):
        if left is None or right is None:
            raise SystemExit(f"event count differs at {events}")
        first = left.split()
        second = right.split()
        if first[1:3] == ["Write", "4014"]:
            remaining = 256
        if remaining and first[1:3] == ["Write", "2004"]:
            remaining -= 1
            if first[1:] == second[1:] and int(first[0]) + 1 == int(second[0]):
                dma_writes += 1
                continue
        if first != second:
            raise SystemExit(f"event {events} expected {left.strip()}, got {right.strip()}")
print(f"Matched {events} events including {dma_writes} DMA writes one cycle later than NesHawk")
