from pathlib import Path

reset = bytes.fromhex("78 d8 a2 ff 9a a9 80 8d 00 20 4c 0a 80")
tick = bytes.fromhex("e6 51 a5 50 18 69 03 85 50")
paint = bytes.fromhex("a9 3f 8d 06 20 a9 00 8d 06 20 a5 50 8d 07 20 a9 00 8d 06 20 8d 06 20 40")
with Path("pulse.nes").open("xb") as output:
    output.write(b"NES\x1a\x01\x01" + bytes(10))
    output.write((reset + tick + paint).ljust(16378, b"\0"))
    output.write(bytes.fromhex("0d 80 00 80 0d 80"))
    output.write(bytes(8192))
