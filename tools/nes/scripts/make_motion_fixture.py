from pathlib import Path
from struct import pack


reset = bytes.fromhex("78 d8 a2 ff 9a")
hide_sprites = bytes.fromhex("a9 ff 9d 00 02 ca d0 fa 8d 00 02")
player = bytes.fromhex("a9 20 85 10 a9 d0 8d 00 02")
enemy_heights = bytes.fromhex("a9 a0 8d 00 03 a9 c0 8d 01 03")
enemy_types = bytes.fromhex("a9 00 8d 10 03 a9 01 8d 11 03")
enemy_columns = bytes.fromhex("a9 60 8d 07 02 a9 a0 8d 0b 02")
tiles = bytes.fromhex("a9 01 8d 01 02 a9 02 8d 05 02 a9 03 8d 09 02")
attributes = bytes.fromhex("a9 00 8d 02 02 8d 06 02 8d 0a 02 85 51")
palette = bytes.fromhex("a9 3f 8d 06 20 a9 11 8d 06 20 a9 30 8d 07 20")
enable_sprites = bytes.fromhex("a9 10 8d 01 20 a9 80 8d 00 20")

tick = bytes.fromhex("e6 51")
latch = bytes.fromhex("a9 01 8d 16 40 a9 00 8d 16 40")
read_buttons = bytes.fromhex("a0 08 ad 16 40 4a 88 d0 f9")
move_right = bytes.fromhex("90 02 e6 10")
load_type = bytes.fromhex("bc 10 03")
rise = bytes.fromhex("bd 00 03 38 f9 00 81 9d 00 03")
move_enemies = bytes.fromhex("a2 01") + load_type + rise + bytes.fromhex("ca 10 f0")

copy_player = bytes.fromhex("a5 10 8d 03 02")
copy_enemies = bytes.fromhex("ad 00 03 8d 04 02 ad 01 03 8d 08 02")
upload = bytes.fromhex("a9 00 8d 03 20 a9 02 8d 14 40")
draw = copy_player + copy_enemies + upload + bytes.fromhex("60")
call_draw = bytes.fromhex("20 e0 80")

program = (reset + hide_sprites + player + enemy_heights + enemy_types + enemy_columns
           + tiles + attributes + palette + call_draw + enable_sprites)
program += pack("<BH", 0x4C, 0x8000 + len(program))
nmi = 0x8000 + len(program)
program += tick + latch + read_buttons + move_right + move_enemies + call_draw + bytes.fromhex("40")
program = program.ljust(0xE0, b"\0") + draw
speeds = bytes([1, 2])
program = program.ljust(0x100, b"\0") + speeds

patterns = b"".join(bytes.fromhex(shape) + bytes(8) for shape in (
    "18 3c 7e ff ff 66 66 66",
    "18 3c 7e ff ff 7e 3c 18",
    "3c 7e e7 c3 c3 e7 7e 3c",
))
with Path("motion.nes").open("xb") as output:
    output.write(b"NES\x1a\x01\x01" + bytes(10))
    output.write(program.ljust(0x3FFA, b"\0"))
    output.write(pack("<HHH", nmi, 0x8000, nmi))
    output.write((bytes(16) + patterns).ljust(8192, b"\0"))
print("The fixture is ready in motion.nes.")
