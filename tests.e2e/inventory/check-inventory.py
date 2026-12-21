import hashlib
import json
import struct
import subprocess
import sys
import tempfile
from pathlib import Path


def inventory_should_measure_shared_images_once_and_keep_failures_separate():
    folder = Path(__file__).resolve().parent
    parent = bytearray(16 + 2 * 262144)
    parent[:8] = bytes.fromhex("4e 45 53 1a 20 00 81 60")
    parent[16:25] = bytes.fromhex("b9 10 80 8d 00 80 6c fc ff")
    parent[32:34] = bytes([9, 8])
    picture = bytes.fromhex("""
        a9 3f 8d 06 20 a9 00 8d 06 20 a9 0f 8d 07 20 a9 30 8d 07 20
        a9 00 8d 06 20 8d 06 20 a9 80 8d 07 20 a9 0a 8d 01 20
        4c 26 c0
    """)
    for index, program in enumerate((picture, bytes([2]))):
        end = 16 + (index + 1) * 262144
        start = end - 16384
        parent[start:start + len(program)] = program
        struct.pack_into("<H", parent, end - 4, 0xC000)
    single = parent[:16 + 262144]
    single[4:8] = bytes.fromhex("10 00 71 40")
    second = parent.copy()
    second[15] = 1
    with tempfile.TemporaryDirectory() as temporary:
        root = Path(temporary)
        manifest = root / "inventory.jsonl"
        result = root / "result"
        with manifest.open("w") as output:
            for index, image in enumerate((single, parent, second, single[:88], single[:16])):
                path = root / f"{index}.nes"
                path.write_bytes(image)
                key = hashlib.sha256(image).hexdigest().upper()
                print(json.dumps(dict(index=index, path=str(path), key=key, requireSplit=index in (1, 2, 4))), file=output)

        command = [sys.executable, folder / "measure.py", manifest, result, *sys.argv[1:]]
        subprocess.run(command, check=True)
        sources = [json.loads(line) for line in (result / "sources.jsonl").read_text().splitlines()]
        games = [json.loads(line) for line in (result / "games.jsonl").read_text().splitlines()]

        assert len(sources) == 5 and len(games) == 3
        assert sources[1]["children"] == sources[2]["children"]
        assert len(sources[1]["children"]) == 2
        assert sources[1]["children"][1] == sources[0]["key"]
        assert sources[4]["error"] and not sources[4]["children"]
        assert len({game["key"] for game in games}) == 3
        assert len({game["runtime"] for game in games}) == 1
        single_game, halted, truncated = sorted(games, key=lambda game: game["index"])
        assert single_game["run"] and single_game["picture"] and single_game["frames"] == 120
        assert halted["build"] and not halted["run"] and halted["failedStage"] == "run"
        assert not truncated["load"] and truncated["failedStage"] == "load"
        before = (result / "games.jsonl").read_bytes()
        subprocess.run([*command, "--resume"], check=True)
        assert (result / "games.jsonl").read_bytes() == before


if __name__ == "__main__":
    inventory_should_measure_shared_images_once_and_keep_failures_separate()
