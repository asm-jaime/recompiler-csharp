import json
import subprocess
import tempfile
from pathlib import Path


def a_menu_with_confirmed_pages_should_keep_searching_while_it_makes_progress():
    root = Path(__file__).resolve().parent
    image = bytearray(16 + 4 * 32768 + 4 * 8192)
    image[:8] = bytes.fromhex("4e 45 53 1a 08 04 20 40")

    def write(bank, address, code):
        data = bytes.fromhex(code)
        offset = 16 + bank * 32768 + address - 0x8000
        image[offset:offset + len(data)] = data

    write(0, 0xFFFC, "00 81")
    write(0, 0x8100, "78 d8 a2 05 bd 00 83 9d 00 03 ca 10 f7 4c 20 81")
    write(0, 0x8120, """
        2c 02 20 10 fb a9 01 8d 16 40 a9 00 8d 16 40
        a2 08 ad 16 40 4a 66 11 ca d0 f7
        a5 12 a6 11 86 12 c9 00 f0 03 4c 20 81
        a5 11 29 08 f0 03 4c a0 81
        a5 11 29 20 f0 03 4c 00 82
        a5 11 29 80 f0 03 4c 20 82
        4c 20 81
    """)
    write(0, 0x81A0, "a5 10 85 20 a5 13 85 21 a5 10 29 01 aa bd c0 81 4c 00 03")
    write(0, 0x81C0, "11 22")
    write(0, 0x8200, "e6 10 a5 10 29 0f 85 10 4c 20 81")
    write(0, 0x8220, "e6 13 a5 13 c9 30 90 04 a9 00 85 13 4c 20 81")
    write(0, 0x8300, "8d ff 9f 6c fc ff")
    write(0, 0x9FFF, "ff")
    for bank in (1, 2):
        write(bank, 0x8080, "a5 20 85 02 a5 21 85 03 4c 88 80")
        write(bank, 0xFFFC, "80 80")
        image[16 + bank * 32768] = bank

    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        parent = work / "menu.nes"
        parent.write_bytes(image)
        manifest = work / "input.jsonl"
        manifest.write_text(json.dumps({"path": str(parent)}) + "\n")
        report = work / "result.jsonl"
        subprocess.run(["dotnet", "run", "-c", "Release", "--project", root, "--", manifest, report], check=True)
        result = json.loads(report.read_text())
        assert result["fromController"], result["reason"]
        assert result["frames"] > 6000
        assert len(result["children"]) == 48 * 16
        assert len({child["key"] for child in result["children"]}) == 48 * 16


if __name__ == "__main__":
    a_menu_with_confirmed_pages_should_keep_searching_while_it_makes_progress()
