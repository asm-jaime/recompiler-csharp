import hashlib
import json
import struct
import subprocess
import sys
import tempfile
from pathlib import Path


def inventory_should_separate_blank_runs_from_crashes_and_resume_by_image():
    folder = Path(__file__).resolve().parent
    with tempfile.TemporaryDirectory(dir=sys.argv[2]) as temp:
        root = Path(temp)
        manifest = root / 'manifest.jsonl'
        with manifest.open('w') as output:
            for index, opcode in enumerate([0x60FE, 0x4E90, 0x60FE]):
                image = bytearray(1024)
                struct.pack_into('>II', image, 0, 0xFFFE00, 0x200)
                struct.pack_into('>HH', image, 0x200, opcode, 0x60FE)
                path = root / f'{index}.bin'
                path.write_bytes(image)
                key = hashlib.sha256(image).hexdigest()
                print(json.dumps(dict(index=index, key=key, path=str(path))), file=output)
        command = [sys.executable, folder / 'inventory.py', manifest, sys.argv[1], root / 'report']
        subprocess.run(command, check=True)
        report = root / 'report' / 'games.jsonl'
        first = report.read_bytes()
        blank, crash = map(json.loads, first.splitlines())
        assert all(row['load'] and row['generate'] and row['build'] for row in (blank, crash))
        assert blank['run'] and blank['frames'] == 1011 and not blank['picture']
        assert blank['failedStage'] == 'picture' and blank['response'] is False
        assert not crash['run'] and crash['failedStage'] == 'run' and crash['frames'] < 120
        assert not list((root / 'report').glob('game-*'))
        subprocess.run(command, check=True)
        assert report.read_bytes() == first


if __name__ == '__main__':
    inventory_should_separate_blank_runs_from_crashes_and_resume_by_image()
