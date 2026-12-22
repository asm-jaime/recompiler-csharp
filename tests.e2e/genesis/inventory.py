import argparse
import hashlib
import json
import os
import re
import resource
import shutil
import subprocess
import tempfile
import time
from pathlib import Path

from PIL import Image


def digest(data):
    return hashlib.sha256(data).hexdigest()


def invoke(directory, command, limit):
    result = subprocess.run(['timeout', '-k', '10', str(limit), 'dotnet', *command],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            cwd=directory, text=True, errors='replace')
    if result.returncode in (124, 137):
        raise RuntimeError(f'Process stopped after limit of {limit}s or killed')
    if result.returncode:
        lines = result.stdout.splitlines()
        errors = [line for line in lines if ' error ' in line]
        raise RuntimeError('\n'.join(errors or lines)[:1800] or f'Exit code {result.returncode}')
    return result.stdout


def snapshots(directory):
    pixels = {}
    for path in sorted(directory.glob('*.png')):
        number = int(path.stem.rsplit('-f', 1)[1])
        with Image.open(path) as image:
            rgb = image.convert('RGB').tobytes()
        pixels[number] = (digest(rgb), rgb != rgb[:3] * (len(rgb) // 3))
    return pixels


def play(directory, script, mode, row):
    path = directory / (mode + '.txt')
    path.write_text(script)
    shots = directory / mode
    try:
        output = invoke(directory, ['bin/Release/net10.0/Game.dll', '--script', path, shots,
                                    'input.bin', '--original'], 180)
    finally:
        pictures = snapshots(shots)
        if mode == 'script':
            row['picture'] = any(visible for _, visible in pictures.values())
            row['firstPicture'] = next((n for n, (_, visible) in pictures.items() if visible), None)
            row['frames'] = max(pictures, default=0)
            row['pictures'] = {n: key for n, (key, _) in pictures.items()}
    if 'script ran 1011 frames;' not in output or 1011 not in pictures:
        raise RuntimeError('Did not complete the 1011-frame script')
    return pictures


def measure(directory, item, cli, script, idle):
    row = dict(index=item['index'], key=item['key'], load=False, generate=False, build=False,
               run=False, picture=False, response=None, frames=0, failedStage='', error='')
    start = time.monotonic()
    stage = 'load'
    image = Path(item['path']).read_bytes()
    if digest(image) != item['key']:
        raise ValueError(f"Source changed at index {item['index']}")
    try:
        if len(image) < 8:
            raise RuntimeError('Incomplete reset vectors')
        (directory / 'input.bin').write_bytes(image)
        row['load'] = True
        stage = 'generate'
        invoke(directory, [cli, 'input.bin', directory / 'game', 'Game'], 180)
        row['generate'] = True
        stage = 'build'
        project = directory / 'game'
        invoke(project, ['build', 'Game.csproj', '-c', 'Release', '--nologo', '-v:q', '-m:1',
                         '-p:RunAnalyzers=false', '-p:UseSharedCompilation=false'], 600)
        row['build'] = True
        (directory / 'input.bin').rename(project / 'input.bin')
        stage = 'run'
        scripted = play(project, script, 'script', row)
        row['run'] = True
        stage = 'idle'
        baseline = play(project, idle, 'idle', row)
        if scripted.keys() != baseline.keys() or scripted[181] != baseline[181]:
            raise RuntimeError('Inconsistent captures before input or mismatched frames')
        row['changed'] = [n for n in scripted if scripted[n] != baseline[n]]
        row['response'] = bool(row['changed'])
        if not row['picture']:
            row['failedStage'] = 'picture'
        elif not row['response']:
            row['failedStage'] = 'input-unconfirmed'
    except RuntimeError as error:
        row.update(failedStage=stage, error=str(error))
    row['seconds'] = round(time.monotonic() - start, 2)
    return row


def inventory(args):
    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    root = args.output.resolve()
    root.mkdir(parents=True, exist_ok=True)
    cli = args.cli.resolve()
    script = Path(__file__).with_name('script.examples.txt').read_text()
    idle = re.sub(r'press \S+ (\d+) (\d+)', lambda m: 'wait ' + str(int(m[1]) + int(m[2])), script)
    identity = {path.name: digest(path.read_bytes()) for path in sorted(cli.parent.glob('*.dll'))}
    identity['script'] = digest(script.encode())
    identity['runner'] = digest(Path(__file__).read_bytes())
    metadata = root / 'identity.json'
    if metadata.exists() and json.loads(metadata.read_text()) != identity:
        raise ValueError('Runner, CLI or script changed. Use a fresh report directory.')
    if not metadata.exists():
        metadata.write_text(json.dumps(identity, indent=2))
    report = root / 'games.jsonl'
    seen = set()
    if report.exists():
        seen = {json.loads(line)['key'] for line in report.read_text().splitlines()}
    with report.open('a') as output:
        for line in args.manifest.read_text().splitlines():
            item = json.loads(line)
            if item['key'] in seen:
                continue
            if (root / 'pause').exists():
                print('Paused between images', flush=True)
                return
            if shutil.disk_usage(root).free < 4 * 1024 ** 3:
                raise RuntimeError('Less than 4 GiB free')
            print(time.strftime('%F %T'), 'start', item['index'], flush=True)
            with tempfile.TemporaryDirectory(dir=root, prefix='game-') as temporary:
                row = measure(Path(temporary), item, cli, script, idle)
            print(json.dumps(row, separators=(',', ':')), file=output, flush=True)
            os.fsync(output.fileno())
            seen.add(row['key'])
            print(time.strftime('%F %T'), row['index'], row['failedStage'] or 'pass',
                  row['frames'], row['seconds'], flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('manifest', type=Path)
    parser.add_argument('cli', type=Path)
    parser.add_argument('output', type=Path)
    inventory(parser.parse_args())
