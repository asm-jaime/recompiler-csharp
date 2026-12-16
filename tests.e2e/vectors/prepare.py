import gzip
import hashlib
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.request import urlopen

root = Path(__file__).resolve().parents[2]
fixtures = root / "fixtures" / "nes6502"
cache = root / "tools" / "oracle-vectors"
cache.mkdir(parents=True, exist_ok=True)
revision = "2f6980a2d95757486c7bee24355c360e40e2a224"
source = f"https://raw.githubusercontent.com/SingleStepTests/65x02/{revision}/nes6502/v1"


def load(line):
    opcode, expected = line.split()
    path = cache / f"{opcode}.json.gz"
    if path.exists():
        data = gzip.decompress(path.read_bytes())
    else:
        with urlopen(f"{source}/{opcode}.json", timeout=90) as response:
            data = response.read()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"SHA-256 mismatch for {opcode}")
    cases = json.loads(data)
    if len(cases) != 10000:
        raise ValueError(f"Unexpected case count for {opcode}")
    if not path.exists():
        path.write_bytes(gzip.compress(data, compresslevel=5, mtime=0))
    return cases[::313]


with ThreadPoolExecutor(4) as pool:
    groups = pool.map(load, (fixtures / "additional.sha256").read_text().splitlines())
    samples = [case for group in groups for case in group]

data = json.dumps(samples, separators=(",", ":")).encode()
(cache / "additional.json.gz").write_bytes(gzip.compress(data, mtime=0))
print(f"Verified additional opcodes, selected {len(samples)} fast cases")

with ThreadPoolExecutor(4) as pool:
    groups = pool.map(load, (fixtures / "unofficial.sha256").read_text().splitlines())
    samples = [case for group in groups for case in group]

data = json.dumps(samples, separators=(",", ":")).encode()
(cache / "unofficial.json.gz").write_bytes(gzip.compress(data, mtime=0))
print(f"Verified unofficial opcodes, selected {len(samples)} fast cases")
