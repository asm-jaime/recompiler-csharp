import argparse
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import time
from pathlib import Path
from xml.etree import ElementTree


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def read_rows(path):
    if path.exists():
        with path.open() as stream:
            for line in stream:
                yield json.loads(line)


def save(report, row):
    print(json.dumps(row, separators=(",", ":")), file=report, flush=True)


def request(worker, **data):
    save(worker.stdin, data)
    line = worker.stdout.readline()
    if not line:
        raise RuntimeError(f"Inventory worker stopped with exit code {worker.wait()}")
    return json.loads(line)


def build(root, projects):
    batch = ElementTree.Element("Project", DefaultTargets="Build")
    group = ElementTree.SubElement(batch, "ItemGroup")
    for directory, _, _ in projects:
        ElementTree.SubElement(group, "Game", Include=str(directory / "Game.csproj"))
    for name in ("Restore", "Build"):
        target = ElementTree.SubElement(batch, "Target", Name=name)
        ElementTree.SubElement(target, "MSBuild", Projects="@(Game)", Targets=name,
                               BuildInParallel="false", ContinueOnError="ErrorAndContinue",
                               Properties="Configuration=Release;RunAnalyzers=false;UseSharedCompilation=false")
    project = root / "Batch.proj"
    ElementTree.ElementTree(batch).write(project, encoding="unicode")
    process = subprocess.run(["dotnet", "build", project, "-c", "Release", "-m:1", "--nologo",
                              "-p:UseSharedCompilation=false", "-p:RunAnalyzers=false"],
                             cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                             timeout=200 * len(projects))
    if process.returncode:
        errors = [line.strip() for line in process.stdout.splitlines() if " error " in line]
        if not errors:
            raise RuntimeError(process.stdout[-1800:])
        return errors
    return []


def record(directory, image, dll, row, frames):
    capture = directory / "capture"
    inputs = []
    for start in range(121, frames + 1, 120):
        for offset, pad in [(0, 8), (6, 0), (12, 128), (42, 129), (58, 2), (76, 32), (90, 64), (112, 0)]:
            if start + offset <= frames:
                inputs.append(f"{start + offset}={pad:02X}")
    try:
        result = subprocess.run(["dotnet", dll, image, "--record", capture, str(frames), *inputs, "--original"],
                                cwd=directory, env={**os.environ, "DOTNET_TieredCompilation": "0"},
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=200)
        success = result.returncode == 0
        message = result.stdout
    except subprocess.TimeoutExpired:
        success = False
        message = "Recording timed out after 200 seconds"
    pixels = capture / "pixels.bin"
    count = 0
    if pixels.is_file():
        with pixels.open("rb") as stream:
            while len(frame := stream.read(61440)) == 61440:
                count += 1
                if not row["picture"] and count >= row["pictureFrom"] and frame != frame[:1] * len(frame):
                    row.update(picture=True, firstPicture=count, pictureHash=hashlib.sha256(frame).hexdigest())
        row[f"pixels{frames}"] = digest(pixels)
    if frames == 120:
        row.update(run=success, frames=count)
    row["checkedFrames"] = count
    if success:
        assert count == frames == len((capture / "frames.log").read_text().splitlines())
        assert pixels.stat().st_size == frames * 61440
        assert (capture / "ram.bin").stat().st_size == frames * 2048
        assert f"{row['region']} frame={frames} " in message
    else:
        row.update(failedStage="run", error=message.strip()[-1800:])
    if capture.is_dir():
        shutil.rmtree(capture)
    return success


def finish(root, projects, report):
    if not projects:
        return
    start = time.monotonic()
    errors = build(root, projects)
    for directory, image, row in projects:
        dll = directory / "bin/Release/net10.0/Game.dll"
        failures = [line for line in errors if str(directory) + os.sep in line]
        if failures:
            row.update(failedStage="build", error="\n".join(failures)[:1800])
        else:
            assert dll.is_file() and digest(dll.parent / "NesRecompiler.Runtime.dll") == row["runtime"]
            row.update(build=True, dll=digest(dll))
            for frames in (120, 480, 900):
                if not record(directory, image, dll, row, frames) or row["picture"]:
                    break
            if not row["picture"] and not row["failedStage"]:
                row.update(failedStage="picture", error="No nonuniform frame after launch")
        assert digest(image) == row["key"]
        save(report, row)
        shutil.rmtree(directory)
    if errors and not any(row["failedStage"] == "build" for _, _, row in projects):
        raise RuntimeError(errors[0])
    print(f"Release {len(projects)} games in {time.monotonic() - start:.1f}s, "
          f"{sum(row['picture'] for _, _, row in projects)} pictures", flush=True)
    projects.clear()


def image_keys(source):
    if source["error"]:
        return []
    return source["children"] or [source["key"]]


def measure(args, worker, root, runtime, templates, sources, games):
    thresholds = json.loads(args.thresholds.read_text()) if args.thresholds else {}
    previous = {row["key"]: row for row in read_rows(Path(sources.name))}
    done = {row["key"] for row in read_rows(Path(games.name))}
    seen = set()
    expected = set()
    projects = []
    for number, task in enumerate(read_rows(args.manifest)):
        index = task.get("index", number)
        path = Path(task["path"]).resolve()
        key = digest(path)
        if key in seen or key != task.get("key", key):
            raise ValueError(f"Duplicate or changed source at index {index}")
        seen.add(key)
        if key in previous and done.issuperset(image_keys(previous[key])):
            expected.update(image_keys(previous[key]))
            continue
        if shutil.disk_usage(root).free < 4 * 1024 ** 3:
            raise RuntimeError("Less than 4 GiB of free disk space")
        database = task.get("database", False)
        source = request(worker, path=str(path), database=database)
        assert source["key"] == key
        source.update(index=index, database=database, runtime=runtime)
        if task.get("requireSplit") and not source["children"] and not source["error"]:
            source["error"] = "No selection extracted from a menu"
        if key in previous:
            assert source == previous[key]
        else:
            save(sources, source)
        for slot, game in enumerate(image_keys(source), start=int(bool(source["children"]))):
            expected.add(game)
            if game in done:
                continue
            directory = root / game
            result = request(worker, output=str(directory), slot=slot)
            assert result.get("key", game) == game
            region = "NTSC" if source["ntsc"] else "Dendy"
            result.update(key=game, parent=key, slot=slot, index=index, runtime=runtime, region=region,
                          build=False, run=False, frames=0, picture=False, firstPicture=0,
                          pictureFrom=thresholds.get(game, 1), failedStage="")
            if result["generate"]:
                image = directory / "rom.nes" if slot else path
                assert digest(image) == game
                assert digest(directory / "Contracts/NesRecompiler.Runtime.dll") == runtime
                assert all(digest(directory / "Runtime" / name) == value for name, value in templates.items())
                result.update(source=digest(directory / "RecompiledProgram.cs"), entry=digest(directory / "Program.cs"))
                projects.append((directory, image, result))
            else:
                result["failedStage"] = "generate" if result["load"] else "load"
                save(games, result)
                if directory.is_dir():
                    shutil.rmtree(directory)
            done.add(game)
            if len(projects) >= 24:
                finish(root, projects, games)
                print(f"Measured {len(done)} distinct images, opened {len(seen)} sources", flush=True)
                if (args.results / "pause").exists():
                    return
    finish(root, projects, games)
    assert seen and previous.keys() <= seen and done == expected
    print(f"Complete. {len(seen)} sources, {len(done)} distinct images.", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("manifest", type=Path)
    parser.add_argument("results", type=Path)
    parser.add_argument("--driver", type=Path, default=Path(__file__).parent / "bin/Release/net10.0/Inventory.dll")
    parser.add_argument("--database", type=Path)
    parser.add_argument("--thresholds", type=Path)
    parser.add_argument("--resume", action="store_true")
    args = parser.parse_args()
    if not __debug__ or os.environ.get("DOTNET_PROCESSOR_COUNT") != "1" or len(os.sched_getaffinity(0)) != 1:
        parser.error("Run through artifacts/nes-proof/one-job with Python assertions enabled")
    folder = args.driver.resolve().parent
    runtime = digest(folder / "NesRecompiler.Runtime.dll")
    templates = {file.name: digest(file) for file in (folder / "Templates/Runtime").glob("*.cs")
                 if file.name != "VideoTransfer.cs"}
    assert templates
    version = {file.name: digest(file) for file in folder.glob("*.dll")}
    version.update(templates=templates, manifest=digest(args.manifest), runner=digest(Path(__file__)))
    command = ["dotnet", args.driver.resolve()]
    if args.database:
        version["database"] = digest(args.database)
        command.append(args.database.resolve())
    if args.thresholds:
        version["thresholds"] = digest(args.thresholds)
    identity = args.results / "identity.json"
    if args.resume:
        if json.loads(identity.read_text()) != version:
            raise ValueError("Cannot resume with different binaries, runner or inputs")
    else:
        args.results.mkdir(parents=True)
        identity.write_text(json.dumps(version, indent=2))
    with (args.results / "sources.jsonl").open("a") as sources, (args.results / "games.jsonl").open("a") as games:
        with tempfile.TemporaryDirectory(prefix="nes-inventory-") as root:
            with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as worker:
                measure(args, worker, Path(root), runtime, templates, sources, games)
                worker.stdin.close()
                if worker.wait():
                    raise RuntimeError("Inventory worker failed")


if __name__ == "__main__":
    main()
