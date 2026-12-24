from pathlib import Path
import re
import sys


def layout(spec):
    seen = set()
    for line, text in enumerate(spec.read_text(encoding="utf-8").splitlines(), 1):
        if not text.strip():
            continue
        match = re.fullmatch(r"(sprites|backgrounds)\s+(chr-[0-9]{3,})\+([0-3][\dA-Fa-f]0)((?:\s+[0-3]{8}){8})", text.strip())
        if not match:
            raise SystemExit(f"Line {line}. Need layer, chr-NNN+HEX and eight rows of eight inks 0..3.")
        layer, sheet, offset, rows = match.groups()
        index = int(offset, 16) // 16
        x, y = index % 8 * 8, index // 8 * 8
        path = Path("resources/graphics") / layer / (sheet + ".png")
        if (path, index) in seen:
            raise SystemExit(f"Duplicate tile on line {line}.")
        seen.add((path, index))
        print(path, x, y)
        yield path, x, y, "".join(rows.split())
    if not seen:
        raise SystemExit("Empty tile list.")


def changes(game, spec):
    from io import BytesIO
    try:
        from PIL import Image
    except ImportError:
        raise SystemExit("Tile edits need Python Pillow.")
    sheets = {}
    for path, x, y, inks in layout(spec):
        file = game / path
        if file not in sheets:
            with Image.open(file) as image:
                if image.mode != "P" or image.size != (64, 64) or image.getextrema()[1] > 3:
                    raise SystemExit(f"Expected indexed 64x64 sheet at {file}.")
                sheets[file] = image.copy()
        for i, ink in enumerate(inks):
            sheets[file].putpixel((x + i % 8, y + i // 8), int(ink))
    for file, sheet in sheets.items():
        buffer = BytesIO()
        sheet.save(buffer, format="PNG", bits=2)
        yield file, buffer.getvalue()


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Use tiles.py SPEC.txt to check the tile list.")
    list(layout(Path(sys.argv[1])))
