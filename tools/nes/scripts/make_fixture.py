from pathlib import Path
import sys

reset = bytes.fromhex("78 d8 a2 ff 9a a9 80 8d 00 20 4c 0a 80")
vectors = bytes.fromhex("0d 80 00 80 0d 80")


def write(name, code, data=b""):
    with Path(name).open("xb") as output:
        output.write(b"NES\x1a\x01\x01" + bytes(10))
        output.write(((reset + code).ljust(256, b"\0") + data).ljust(16378, b"\0"))
        output.write(vectors)
        output.write(bytes(8192))


paint = bytes.fromhex("a9 3f 8d 06 20 a9 00 8d 06 20 a5 50 8d 07 20 a9 00 8d 06 20 8d 06 20 40")
kind = "pulse"
if len(sys.argv) > 1:
    kind = sys.argv[1]
match kind:
    case "pulse":
        write("pulse.nes", bytes.fromhex("e6 51 a5 50 18 69 03 85 50") + paint)
    case "table":
        steps = bytes.fromhex("e6 51 a5 51 29 03 aa bd 00 81 85 50 18 65 52 85 52 40")
        write("steps.nes", steps, bytes.fromhex("01 02 03 04"))
    case _:
        raise SystemExit("Use pulse or table.")
