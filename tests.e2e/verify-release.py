import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
import zipfile


def run(*command, success=True):
    result = subprocess.run(command, capture_output=True, text=True)
    if (result.returncode == 0) != success:
        raise RuntimeError(f"{command}\n{result.stdout}\n{result.stderr}")
    return (result.stdout if success else result.stderr).strip()


def cli_should_ship_both_no_mods_launchers(entries):
    for extension in ("sh", "ps1"):
        launcher = f"Templates/command.play-no-mods.{extension}"
        assert launcher in entries, f"Missing {launcher}"


def cli_should_include_instructions_for_the_extracted_archive(archive, prefix=""):
    guide = archive.read(prefix + "README.md").decode("utf-8")
    assert "./nes-recompile " in guide
    assert "nes-recompile.exe" in guide


def skills_should_name_only_guides_in_the_archive(archive, top):
    entries = archive.namelist()
    for name in ("recompile.md", "mod.md"):
        text = archive.read(f"{top}/skills/{name}").decode("utf-8")
        for guide in re.findall(r"resources\.howto/[\w.-]+\.txt", text):
            assert f"{top}/{guide}" in entries, f"Missing {guide}"


def release_should_ship_two_clis_and_a_portable_skill(release, work):
    names = {f"nes-recompiler-{runtime}.zip" for runtime in ("linux-x64", "win-x64")}
    assert {p.name for p in release.iterdir()} == names | {"checksums.txt"}
    lines = (release / "checksums.txt").read_text().splitlines()
    assert len(lines) == len(names)
    for line in lines:
        digest, name = line.split()
        names.remove(name)
        path = release / name
        assert hashlib.sha256(path.read_bytes()).hexdigest() == digest
        with zipfile.ZipFile(path) as archive:
            assert archive.testzip() is None
            entries = archive.namelist()
            assert all(item.startswith("nes-recompiler/") for item in entries)
            assert not any(item.lower().endswith((".nes", ".sav", ".pcm", ".bin", ".pdb", "trusted-mods.txt",
                                                  "command.release.settings")) for item in entries)
            skill = [item for item in entries if item.startswith(("nes-recompiler/skills/", "nes-recompiler/tools/nes/"))]
            assert not any(item.endswith((".dll", ".exe")) for item in skill)
            assert {item for item in skill if "/skills/" in item} == {"nes-recompiler/skills/recompile.md", "nes-recompiler/skills/mod.md"}
            assert "nes-recompiler/tools/nes/templates/command.release.sh" in entries
            for reference in ("investigate", "mods", "graphics", "verification"):
                assert f"nes-recompiler/tools/nes/guides/{reference}.md" in entries
            skills_should_name_only_guides_in_the_archive(archive, "nes-recompiler")
            prefix = "nes-recompiler/cli/"
            cli = [item[len(prefix):] for item in entries if item.startswith(prefix)]
            assert {"genesis-recompile.dll", "Recompiler.Core.dll", "Retro.Modding.dll"} <= set(cli)
            cli_should_ship_both_no_mods_launchers(cli)
            cli_should_include_instructions_for_the_extracted_archive(archive, prefix)
            assert "Templates/Host/GameMods.cs" in cli and "Templates/Runtime/GameplayHooks.cs" in cli
            assert {"OpenBIOS-LICENSE.txt", "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT", "Roslyn-ThirdPartyNotices.rtf"} <= set(cli)
            if name.endswith("win-x64.zip"):
                assert archive.read(prefix + "nes-recompile.exe").startswith(b"MZ")
                assert "coreclr.dll" in cli
            else:
                assert archive.read(prefix + "nes-recompile").startswith(b"\x7fELF")
                assert "libcoreclr.so" in cli
                for item in skill:
                    archive.extract(item, work / "skill download")
    return work / "skill download/nes-recompiler/tools/nes"


def kit_should_turn_the_rom_in_its_folder_into_a_ready_game_and_point_agents_to_the_skill(release, work):
    # Arrange
    windows = os.name == "nt"
    runtime = "win-x64" if windows else "linux-x64"
    package = release / f"nes-recompiler-{runtime}.zip"
    with zipfile.ZipFile(package) as archive:
        entries = archive.namelist()
        claude = archive.getinfo("nes-recompiler/CLAUDE.md")
        claude_text = archive.read(claude).decode()
    target = work / "kit download"
    target.mkdir()
    if windows:
        with zipfile.ZipFile(package) as archive:
            archive.extractall(target)
    else:
        subprocess.run(["unzip", "-q", package, "-d", target], check=True)
    kit = target / "nes-recompiler"
    executable = "cli/nes-recompile.exe" if windows else "cli/nes-recompile"
    script, other = ("start.ps1", "start.sh") if windows else ("start.sh", "start.ps1")
    for entry in ("START.txt", "AGENTS.md", "CLAUDE.md", script, "tools/kit.py", "rom/PUT-YOUR-NES-FILE-HERE.txt",
                  executable, "skills/mod.md", "skills/recompile.md", "tools/nes/scripts/speed.py"):
        assert f"nes-recompiler/{entry}" in entries, entry
    assert f"nes-recompiler/{other}" not in entries and "nes-recompiler/start.py" not in entries
    assert all(entry.startswith("nes-recompiler/") for entry in entries)
    if windows:
        assert claude_text == "@AGENTS.md\n"
        start = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(kit / "start.ps1")]
        command_text = "start.ps1"
    else:
        assert claude.external_attr >> 28 == 0o12 and claude_text == "AGENTS.md"
        assert (kit / "CLAUDE.md").is_symlink() and os.readlink(kit / "CLAUDE.md") == "AGENTS.md"
        start = [str(kit / "start.sh")]
        command_text = "./start.sh"
    version = (kit / "tools/nes/VERSION").read_text().strip()
    agents = (kit / "AGENTS.md").read_text(encoding="utf-8")
    assert "skills/mod.md" in agents and "tools/nes/guides/start.md" in agents and command_text in agents and "{" not in agents
    guide = (kit / "START.txt").read_text(encoding="utf-8")
    assert command_text in guide and "{" not in guide
    empty = subprocess.run(start, capture_output=True, text=True)
    subprocess.run([sys.executable, kit / "tools/nes/scripts/make_fixture.py"], cwd=kit / "rom",
                   check=True, capture_output=True)
    mod = work / "Tiny.zip"
    with zipfile.ZipFile(mod, "w") as archive:
        archive.writestr("Tiny.dll", b"not a real assembly")
        archive.writestr("Tiny.json", "{}")

    # Act
    ready = subprocess.run(start + ["--frames", "6"], capture_output=True, text=True)
    again = subprocess.run(start, capture_output=True, text=True)
    play = subprocess.run(start + ["play", "--dry-run"], capture_output=True, text=True)
    installed = subprocess.run(start + ["install", str(mod), "--yes"], capture_output=True, text=True)

    # Assert
    assert empty.returncode != 0 and "rom" in empty.stderr + empty.stdout, empty
    assert ready.returncode == 0, ready.stdout + ready.stderr
    game = kit / "game"
    assert (game / "rom.nes").read_bytes() == (kit / "rom/pulse.nes").read_bytes()
    assert (game / "gameplay-input.txt").is_file()
    player = game / "bin/Release/net10.0"
    assert (player / "Game.dll").is_file()
    if windows:
        assert (kit / "tools/SDL2.dll").is_file() and (player / "SDL2.dll").is_file()
    assert "Ready" in ready.stdout and "AI agent" in ready.stdout and command_text in ready.stdout, ready.stdout
    assert again.returncode == 0 and "already" in again.stdout and "Tracing" not in again.stdout, again.stdout
    assert play.returncode == 0 and "--play" in play.stdout and "Game.dll" in play.stdout, play.stdout + play.stderr
    assert installed.returncode == 0, installed.stdout + installed.stderr
    assert (player / "mods/Tiny.dll").read_bytes() == b"not a real assembly"
    assert (player / "mods/Tiny.json").is_file()
    digest = hashlib.sha256(b"not a real assembly").hexdigest()
    assert digest in (player / "trusted-mods.txt").read_text()
    assert version in subprocess.run([kit / executable, "--version"], capture_output=True, text=True).stdout


def installer_should_reject_damage_and_overwrites(release, work, skill):
    target = work / "portable cli"
    install = (sys.executable, skill / "scripts/install.py", "--destination", target)
    expected = Path(run(*install))
    assert not target.exists()
    broken = work / "broken"
    broken.mkdir()
    shutil.copy(release / "checksums.txt", broken)
    for runtime in ("linux-x64", "win-x64"):
        (broken / f"nes-recompiler-{runtime}.zip").write_bytes(b"broken")
    assert "SHA-256" in run(*install, "--from-dir", broken, success=False)
    assert not target.exists()
    cli = Path(run(*install, "--from-dir", release))
    assert cli == expected
    assert "already exists" in run(*install, "--from-dir", release, success=False)
    version = (skill / "VERSION").read_text().strip()
    assert run(cli, "--version") == version
    assert version == (Path(__file__).resolve().parents[1] / "tools/nes/VERSION").read_text().strip()
    return cli


def ram_lookup_should_find_indexed_and_indirect_sites(work, skill):
    game = work / "indexed"
    game.mkdir()
    (game / "instructions.tsv").write_text(
        "CPU\tPRG\tOperation\tMode\tOperand\n"
        "8010\t00010\tStoreAccumulator\tAbsoluteX\t0310\n"
        "8013\t00013\tLoadAccumulator\tIndirectIndexed\t0010\n"
        "8015\t00015\tStoreAccumulator\tAbsolute\t0311\n")
    (game / "fields.tsv").write_text(
        "Address\tWritersPRG\tReadersPRG\tEvidence\n0311\t00010:2\t00013:2\ttrace\n")
    hits = json.loads(run(sys.executable, skill / "scripts/inspect_game.py", "ram", game, "0311"))
    assert [row["PRG"] for row in hits] == ["00010", "00013"], hits


def scan_should_find_a_transient_actor_change_missed_by_a_single_frame_diff(work, skill):
    before = work / "idle"
    after = work / "moving"
    for folder, positions in [(before, [2, 3, 4, 5, 6]), (after, [2, 3, 8, 5, 6])]:
        folder.mkdir()
        with (folder / "ram.bin").open("wb") as output:
            previous = 0
            for tick, position in enumerate(positions):
                frame = bytearray(2048)
                frame[7] = tick
                frame[0x126] = position
                frame[0x24a] = previous
                output.write(frame)
                previous = position
    inspect = (sys.executable, skill / "scripts/inspect_game.py")
    assert json.loads(run(*inspect, "diff", before, after, "5")) == {}
    scan = (*inspect, "scan", before, after)
    result = json.loads(run(*scan, "2", "5"))
    assert result["changed"] == 2
    actor, copy = result["rows"]
    assert actor == {"address": "0126", "first": 3, "last": 3, "frames": 1, "before": 4, "after": 8}
    assert copy["address"] == "024A" and copy["first"] == copy["last"] == 4
    assert copy["matches_previous"] == ["0126"]
    assert json.loads(run(*scan, "1", "2"))["changed"] == 0
    for first, last in [("0", "2"), ("4", "3"), ("1", "6")]:
        assert "frame" in run(*scan, first, last, success=False).lower()
    (after / "ram.bin").write_bytes(bytes([1]) * 2048 + bytes(2047))
    assert "frame" in run(*scan, "1", "2", success=False).lower()
    full = work / "all rows.json"
    result = json.loads(run(*scan, "1", "1", "--output", full))
    assert len(result["rows"]) == 20 and result["changed"] == 2048
    assert len(json.loads(full.read_text())["rows"]) == result["changed"]
    assert "exists" in run(*scan, "1", "1", "--output", full, success=False).lower()


def compare_should_locate_first_differences_and_require_exact_undo(work, skill):
    before, after = work / "clean", work / "edited"
    before.mkdir()
    for name, content in [("ram.bin", bytes(4096)), ("frames.log", b"one\ntwo\n"),
                          ("pixels.bin", bytes(2 * 256 * 240)), ("events.log", b"1 Write 2000 80\n"),
                          ("audio.pcm", bytes(6))]:
        (before / name).write_bytes(content)
    shutil.copytree(before, after)
    compare = (sys.executable, skill / "scripts/inspect_game.py", "compare", before, after)
    assert json.loads(run(*compare, "--expect", "same"))["equal"]
    assert "identical" in run(*compare, "--expect", "changed", success=False)
    (after / "ram.bin").write_bytes(bytes(4095) + b"X")
    (after / "pixels.bin").write_bytes(bytes(256 * 240) + b"X" + bytes(256 * 240 - 1))
    (after / "events.log").write_bytes(b"2 Write 2000 80\n")
    (after / "audio.pcm").write_bytes(bytes(4))
    report = json.loads(run(*compare, "--expect", "changed"))
    assert not report["equal"]
    assert report["first"] == {"ram.bin": 2, "frames.log": None, "pixels.bin": 2,
                               "events.log": 1, "audio.pcm": 3}
    assert "pixels.bin" in run(*compare, "--expect", "same", success=False)
    (after / "audio.pcm").unlink()
    assert "audio.pcm" in run(*compare, success=False)


def skill_example_should_build_change_pixels_and_restore_all_recordings(work, skill, cli):
    demo = work / "independent replay"
    demo.mkdir()
    home = work / "empty home"
    home.mkdir()
    guide = (skill / "guides/example.md").read_text(encoding="utf-8")
    commands = [block.split("```", 1)[0] for block in guide.split("```sh\n")[1:]]
    assert commands
    environment = dict(os.environ, HOME=str(home), skill=str(skill), cli=str(cli),
                       DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    result = subprocess.run(["bash", "-eu", "-o", "pipefail", "-c", "\n".join(commands)],
                            cwd=demo, env=environment, capture_output=True, text=True)
    assert result.returncode == 0, result.stdout + result.stderr
    for block in guide.split("```text\n")[1:]:
        for line in block.split("```", 1)[0].splitlines():
            assert line in result.stdout, (line, result.stdout)
    for folder, step in [("before", 3), ("changed", 4), ("restored", 3)]:
        ram = (demo / "check" / folder / "ram.bin").read_bytes()
        pixels = (demo / "check" / folder / "pixels.bin").read_bytes()
        expected = bytes(tick * step for tick in range(6))
        assert ram[0x50::2048] == expected and ram[0x51::2048] == bytes(range(6))
        assert pixels[::256 * 240] == expected
    for name in ("ram.bin", "frames.log", "pixels.bin", "audio.pcm", "events.log"):
        assert (demo / "check/before" / name).read_bytes() == (demo / "check/restored" / name).read_bytes()
    with zipfile.ZipFile(demo / "kit/Extra/artifacts/Extra.zip") as archive:
        assert sorted(archive.namelist()) == ["Extra.dll", "Extra.json"]


def example_table_should_find_the_value_edit_a_copy_and_check_the_change(work, skill, cli):
    # Arrange
    demo = work / "table example"
    demo.mkdir()
    guide = (skill / "guides/example-table.md").read_text(encoding="utf-8")
    commands = [block.split("```", 1)[0] for block in guide.split("```sh\n")[1:]]
    environment = dict(os.environ, HOME=str(work), skill=str(skill), cli=str(cli),
                       DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")

    # Act
    result = subprocess.run(["bash", "-eu", "-o", "pipefail", "-c", "\n".join(commands)], cwd=demo,
                            env=environment, capture_output=True, text=True)

    # Assert
    assert result.returncode == 0, result.stdout + result.stderr
    for block in guide.split("```text\n")[1:]:
        for line in block.split("```", 1)[0].splitlines():
            assert line in result.stdout, (line, result.stdout)
    image = (demo / "steps/rom.nes").read_bytes()
    assert image[16 + 0x101] == 0x02 and (demo / "faster/rom.nes").read_bytes() == image


def example_motion_should_find_speed_table_and_change_one_actor_type(work, skill, cli):
    demo = work / "motion example"
    demo.mkdir()
    home = work / "motion home"
    home.mkdir()
    guide = (skill / "guides/example-motion.md").read_text(encoding="utf-8")
    commands = [block.split("```", 1)[0] for block in guide.split("```sh\n")[1:]]
    assert commands
    environment = dict(os.environ, HOME=str(home), skill=str(skill), cli=str(cli),
                       DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    result = subprocess.run(["bash", "-eu", "-o", "pipefail", "-c", "\n".join(commands)],
                            cwd=demo, env=environment, check=True, stdout=subprocess.PIPE, text=True)
    excerpts = [block.split("```", 1)[0] for block in guide.split("```text\n")[1:]]
    assert len(excerpts) == len(commands)
    for excerpt in excerpts:
        assert excerpt in result.stdout, excerpt

    check = demo / "check"
    before = (check / "before/ram.bin").read_bytes()
    changed = (check / "changed/ram.bin").read_bytes()
    ticks = range(9)
    for ram, speed in [(before, 2), (changed, 4)]:
        assert ram[0x51::2048] == bytes(ticks)
        assert ram[0x10::2048] == ram[0x203::2048] == bytes(0x20 + tick for tick in ticks)
        assert ram[0x300::2048] == ram[0x204::2048] == bytes(0xA0 - tick for tick in ticks)
        assert ram[0x301::2048] == ram[0x208::2048] == bytes(0xC0 - speed * tick for tick in ticks)
        assert ram[0x310::2048] == bytes(9) and ram[0x311::2048] == bytes([1] * 9)
    differences = {i % 2048 for i, (old, new) in enumerate(zip(before, changed)) if old != new}
    assert differences == {0x301, 0x208}
    assert (check / "before/pixels.bin").read_bytes() != (check / "changed/pixels.bin").read_bytes()
    for name in ("ram.bin", "frames.log", "pixels.bin", "audio.pcm", "events.log"):
        assert (check / "before" / name).read_bytes() == (check / "restored" / name).read_bytes()


def speed_search_should_measure_each_table_byte_and_rank_the_requested_actor_first(work, skill, cli):
    # Arrange
    demo = work / "speed search"
    demo.mkdir()
    subprocess.run([sys.executable, skill / "scripts/make_motion_fixture.py"], cwd=demo, check=True,
                   capture_output=True)
    game = demo / "motion"
    run(cli, demo / "motion.nes", game, "--trace", "9", "1=80")
    shutil.copy(demo / "motion.nes", game / "rom.nes")
    (game / "gameplay-input.txt").write_text("1=80\n")
    source = (game / "Recompiled/Data/Rom_00.cs").read_bytes()
    search = [sys.executable, skill / "scripts/speed.py", game, demo / "speed", "0301", "--faster",
              "--keep", "0300", "--frames", "9", "--approve-test"]

    # Act
    partial = run(*search, "--budget", "0")
    finished = run(*search)
    again = run(*search)

    # Assert
    assert "Not finished" in partial and "Run the same command again" in partial, partial
    assert "Not finished" not in finished, finished
    lines = finished.splitlines()
    best = next(line for line in lines if line.startswith("Best "))
    assert best.startswith("Best 00101:02:04 Table_00100"), finished
    row = next(line for line in lines if line.startswith("00100:01:02 "))
    assert "keep changed" in row and "0300" in row, finished
    row = next(line for line in lines if line.startswith("00101:02:01 "))
    assert "slower" in row, finished
    assert f"edit.py copy {game}" in finished and "--table 00101:02:04" in finished, finished
    assert again.count("Best 00101:02:04") == 1 and "Measured 0 new" in again, again
    assert (game / "Recompiled/Data/Rom_00.cs").read_bytes() == source
    assert not (game / "bin").exists()


def example_actor_window_should_keep_current_input_and_ignore_future_changes(work, skill, cli):
    example = work / "window"
    example.mkdir()
    subprocess.run([sys.executable, skill / "scripts/make_fixture.py"], cwd=example, check=True)
    game = example / "Game"
    run(cli, example / "pulse.nes", game, "--trace", "6")
    shutil.copy(example / "pulse.nes", game / "rom.nes")
    pads = game / "gameplay-input.txt"
    pads.write_text("1=80,00\n5=00,00\n")
    record = example / "sample"
    tool = (sys.executable, skill / "scripts/actors.py", game, record, "1", "4", "X")
    run(*tool, success=False)
    run(*tool, "--approve-test")
    frames = (record / "frames.log").read_text().splitlines()
    assert len(frames) == 4 and frames[-1].endswith(" 80")
    assert pads.read_text() == "1=80,00\n5=00,00\n"


def example_table_edit_should_change_live_data_and_restore_clean_replay(work, skill, cli):
    game, edited, out = work / "PulseTable", work / "Edited", work / "Proof"
    rom = work / "table.nes"
    code = bytes.fromhex("78 d8 a2 ff 9a a9 80 8d 00 20 4c 0a 80 e6 51 a6 51 bd 00 81 85 50 40")
    program = code.ljust(256, b"\0") + bytes(range(1, 10))
    rom.write_bytes(b"NES\x1a\x01\x01" + bytes(10) + program.ljust(16378, b"\0")
                    + bytes.fromhex("0d 80 00 80 0d 80") + bytes(8192))
    run(cli, rom, game, "--trace", "6")
    shutil.copy(rom, game / "rom.nes")
    scripts = skill / "scripts"
    run(sys.executable, scripts / "edit.py", "copy", game, edited, "--table", "00101:02:44")
    check = (sys.executable, scripts / "check.py", game, edited, out, "--frames", "6",
             "--change", "ram", "--keep", "audio", "pixels", "--ram", "2:50:02:44", "2:51:01:01")
    run(*check, success=False)
    assert not out.exists()
    assert "undo OK" in run(*check, "--approve-test")
    for name in ("ram.bin", "pixels.bin", "events.log", "frames.log", "audio.pcm"):
        assert (out / "before" / name).read_bytes() == (out / "restored" / name).read_bytes()
    assert not (game / "bin").exists() and not (edited / "bin").exists()
    run(*check, "--approve-test", success=False)


def typed_mod_should_use_only_offered_targets_and_test_in_a_fresh_copy(work, skill, cli):
    example = work / "typed"
    example.mkdir()
    subprocess.run([sys.executable, skill / "scripts/make_fixture.py"], cwd=example, check=True)
    game = example / "Pulse"
    run(cli, example / "pulse.nes", game, "--trace", "6")
    shutil.copy(example / "pulse.nes", game / "rom.nes")
    mod = example / "Step"
    tool = (sys.executable, skill / "scripts/mod.py")
    target = "amount.ram-50.u8.add-3/1"
    assert target in run(*tool, "list", game)
    assert "target" in run(*tool, "new", game, mod, "unknown", success=False)
    assert "outside" in run(*tool, "new", game, game / "mod", target, success=False)
    run(*tool, "new", game, mod, target, "--value", "4")
    assert "empty" in run(*tool, "new", game, mod, target, success=False)
    profile = json.loads((mod / "Step.json").read_text())["profiles"]
    assert profile[hashlib.sha256((game / "rom.nes").read_bytes()).hexdigest()]["target"] == target
    trial = (sys.executable, skill / "scripts/trial.py", game, mod, example / "trial")
    assert "approve-test" in run(*trial, success=False)
    assert not (example / "trial").exists()
    output = run(*trial, "--approve-test")
    assert "undo OK" in output
    assert "RESULT: changed" in output and "Stop editing" in output, output
    assert "already installed and played the mod in a separate test copy" in output, output
    assert (example / "trial/source/Step.json").read_bytes() == (mod / "Step.json").read_bytes()
    assert (example / "trial/source/Gameplay.cs").exists()
    with zipfile.ZipFile(example / "trial/Step.zip") as tested:
        assert sorted(tested.namelist()) == ["Step.dll", "Step.json"]
    assert f"ZIP {example / 'trial/Step.zip'}" in output, output
    assert not list(game.rglob("trusted-mods.txt"))
    assert not list((example / "trial").rglob("trusted-mods.txt"))
    assert "exists" in run(*trial, "--approve-test", success=False)
    assert (example / "trial/changed/ram.bin").read_bytes()[0x50::2048] == bytes(range(0, 24, 4))


def action_table_should_show_both_inputs_for_observed_positions(work, skill, cli):
    game = work / "positions"
    game.mkdir()
    (game / "rom.nes").write_bytes(bytes(32))
    (game / "Contracts").mkdir()
    shutil.copy(cli.parent / "Retro.Modding.dll", game / "Contracts")
    (game / "Gameplay").mkdir()
    target = "horizontal-action.ram-40-44/1"
    (game / "Gameplay/README.txt").write_text(f"Typed Replace target {target} can change Turn.")
    (game / "choices.tsv").write_text(
        "Decision\tFrame\tEntryX\tEntryY\tOtherX\tOtherY\tResultHex\tPossibleEffect\tIndex\n"
        "Turn\t5\t15\t8\t12\t7\t01\tDecreaseX\t2\n")
    mod = work / "Turn"
    run(sys.executable, skill / "scripts/mod.py", "new", game, mod, target)
    run("dotnet", "build", mod / "Turn.csproj", "-c", "Release", "-warnaserror")
    output = run(sys.executable, skill / "scripts/actions.py", game, mod / "bin/Release/net10.0/Turn.dll",
                 work / "table", "--approve-test")
    assert "2 15,8 12,7 DecreaseX IncreaseX" in output, output


def action_list_should_show_sample_and_build_one_method_from_command(work, skill, cli):
    game = work / "scene"
    game.mkdir()
    (game / "rom.nes").write_bytes(bytes(32))
    (game / "Contracts").mkdir()
    shutil.copy(cli.parent / "Retro.Modding.dll", game / "Contracts")
    (game / "Gameplay").mkdir()
    target = "horizontal-action.ram-80-88/1"
    (game / "Gameplay/README.txt").write_text(f"Typed Replace target {target} can change Select.")
    (game / "choices.tsv").write_text(
        "Decision\tFrame\tEntryX\tEntryY\tOtherX\tOtherY\tResultHex\tPossibleEffect\tIndex\n"
        "Select\t16\t20\t3\t12\t4\t01\tDecreaseX\t6\n")
    tool = (sys.executable, skill / "scripts/mod.py")
    listing = run(*tool, "list", game)
    assert "16 6 20,3 12,4 DecreaseX" in listing, listing
    mod = work / "OneWay"
    body = "if (choice.Slot == 6) { return HorizontalAction.IncreaseX; } return choice.Original;"
    run(*tool, "new", game, mod, target, "--body", body)
    run("dotnet", "build", mod / "OneWay.csproj", "-c", "Release", "-warnaserror")
    result = run(sys.executable, skill / "scripts/actions.py", game, mod / "bin/Release/net10.0/OneWay.dll",
                 work / "sample", "--approve-test")
    assert "6 20,3 12,4 IncreaseX IncreaseX" in result


def position_samples(game, cli):
    game.mkdir()
    (game / "rom.nes").write_bytes(bytes(32))
    (game / "Contracts").mkdir()
    shutil.copy(cli.parent / "Retro.Modding.dll", game / "Contracts")
    (game / "Gameplay").mkdir()
    target = "horizontal-action.ram-70-71/1"
    (game / "Gameplay/README.txt").write_text(target)
    (game / "choices.tsv").write_text(
        "Frame\tEntryX\tEntryY\tOtherX\tOtherY\tIndex\n"
        "1\t6\t4\t2\t7\t1\n2\t0\t9\t4\t8\t2\n3\t7\t8\t7\t8\t3\n")
    return target


def action_conditions_should_set_direction_and_keep_unmatched_inputs(work, skill, cli):
    game = work / "switches"
    target = position_samples(game, cli)
    mod = work / "SwitchesMod"
    tool = (sys.executable, skill / "scripts/mod.py")
    listing = run(*tool, "list", game, mod)
    assert f"{target} --left-if" in listing, listing
    command = (*tool, "new", game, mod, target)
    run(*command, "--left-if", "dy < 0", "--value", "1", success=False)
    run(*command, "--left-if", "dy < 0", "--right-if", "dx == -4")
    run("dotnet", "build", mod / "SwitchesMod.csproj", "-c", "Release", "-warnaserror")
    result = run(sys.executable, skill / "scripts/actions.py", game,
                 mod / "bin/Release/net10.0/SwitchesMod.dll", work / "directions", "--approve-test")
    assert "1 6,4 2,7 DecreaseX DecreaseX" in result, result
    assert "2 0,9 4,8 IncreaseX IncreaseX" in result, result
    assert "3 7,8 7,8 DecreaseX IncreaseX" in result, result


def action_move_should_use_one_condition_with_both_sides_and_ties(work, skill, cli):
    game = work / "motion"
    target = position_samples(game, cli)
    tool = (sys.executable, skill / "scripts/mod.py")
    assert "move " in run(*tool, "list", game)
    for mode, first, second in [
        ("toward", "DecreaseX DecreaseX", "IncreaseX IncreaseX"),
        ("away", "IncreaseX IncreaseX", "DecreaseX DecreaseX"),
        ("left", "DecreaseX DecreaseX", "DecreaseX DecreaseX"),
        ("right", "IncreaseX IncreaseX", "IncreaseX IncreaseX"),
    ]:
        mod = work / mode
        condition = "dy <= 1" if mode in ("toward", "away") else "choice.Slot != 3"
        run(*tool, "move", game, mod, mode, "--when", condition)
        run("dotnet", "build", mod / f"{mode}.csproj", "-c", "Release", "-warnaserror")
        result = run(sys.executable, skill / "scripts/actions.py", game,
                     mod / f"bin/Release/net10.0/{mode}.dll", work / f"{mode}Results", "--approve-test")
        assert f"1 6,4 2,7 {first}" in result, result
        assert f"2 0,9 4,8 {second}" in result, result
        assert "3 7,8 7,8 DecreaseX IncreaseX" in result, result
    (game / "Gameplay/README.txt").write_text(target + "\nhorizontal-action.ram-72-73/1")
    command = (*tool, "move", game, work / "Ambiguous", "right", "--when", "dy > 1")
    assert "--target" in run(*command, success=False)
    run(*command, "--target", target)


def action_preview_should_print_one_runnable_command_and_only_movement_data(work, skill, cli):
    game = work / "position preview"
    target = position_samples(game, cli)
    (game / "Gameplay/README.txt").write_text(target + "\namount.ram-90.u8.add-3/1")
    mod = work / "Preview"
    command = (sys.executable, skill / "scripts/mod.py", "move", game, mod)
    preview = run(*command)
    assert not mod.exists()
    assert target in preview and "1 1 6,4 2,7" in preview, preview
    assert "amount." not in preview and "--body" not in preview and " new " not in preview
    next_command, = [line for line in preview.splitlines() if line.startswith("python3 ")]
    run(*command, "left", success=False)
    run(*command, "--when", "dx < 0", success=False)
    run(*shlex.split(next_command.replace("DIRECTION", "right").replace("CONDITION", "dy > 0")))
    assert "if (dy > 0)" in (mod / "Gameplay.cs").read_text()


def move_should_report_which_observed_choices_the_condition_changes(work, skill, cli):
    # Arrange
    game = work / "guarded rows"
    target = position_samples(game, cli)
    (game / "choices.tsv").write_text(
        "Decision\tFrame\tEntryX\tEntryY\tOtherX\tOtherY\tResultHex\tPossibleEffect\tIndex\n"
        "Select\t10\t12\t5\t10\t5\t01\tDecreaseX\t1\n"
        "Select\t11\t20\t5\t10\t5\t01\tDecreaseX\t2\n"
        "Select\t12\t11\t8\t10\t5\t01\tDecreaseX\t3\n"
        "Select\t13\t9\t5\t10\t5\t02\tIncreaseX\t1\n"
        "Select\t14\t8\t5\t10\t5\t01\tDecreaseX\t2\n")
    tool = (sys.executable, skill / "scripts/mod.py", "move", game)

    # Act
    preview = run(*tool, work / "Unused")
    near = run(*tool, work / "Near", "away", "--when", "dy == 0 && Math.Abs(dx) <= 2")
    touching = run(*tool, work / "Touching", "away", "--when", "dx == 0 && dy == 0")

    # Assert
    assert target in preview
    assert "Other is the same position for every slot in each frame" in preview, preview
    assert "changes 2 of 5 observed choices" in near, near
    assert "10 1 12,5 10,5 2 0 DecreaseX -> IncreaseX" in near, near
    assert "13 1 9,5 10,5 -1 0 IncreaseX -> DecreaseX" in near, near
    assert "14 2" not in near.split("unchanged")[0], near
    assert "Changed rows have dx from -1 to 2 and dy from 0 to 0" in near, near
    code = (work / "Near/Gameplay.cs").read_text()
    assert "bool otherIsRight = choice.Other.X > choice.Entry.X;" in code, code
    assert "if (otherIsRight)" in code and "Do not edit" in near, near
    assert "changes none of the 5 observed choices" in touching, touching
    assert (work / "Touching/Gameplay.cs").exists()
    assert "run move again" in touching and "delete" not in touching, touching


def list_should_filter_number_targets_by_current_value(work, skill, cli):
    # Arrange
    game = work / "numbers"
    position_samples(game, cli)
    (game / "Gameplay/README.txt").write_text(
        "pair.ram-5A1-5B1.u8.value-5/1 pair.ram-5A0-5B0.u8.value-1/1 amount.ram-18.u8.add-8/1 "
        "amount.ram-30.u8.subtract-5/1 horizontal-action.ram-70-71/1")

    # Act
    five = run(sys.executable, skill / "scripts/mod.py", "list", game, work / "Lives", "--number", "5")
    none = run(sys.executable, skill / "scripts/mod.py", "list", game, work / "Lives", "--number", "7")

    # Assert
    assert "pair.ram-5A1-5B1.u8.value-5/1" in five and "amount.ram-30.u8.subtract-5/1" in five, five
    assert "value-1/1" not in five and "add-8" not in five and "horizontal-action" not in five, five
    assert "--value N" in five, five
    assert "No number target" in none, none


def move_should_replace_its_own_mod_files_when_run_again(work, skill, cli):
    # Arrange
    game = work / "rerun"
    position_samples(game, cli)
    mod = work / "Rerun"
    tool = (sys.executable, skill / "scripts/mod.py", "move", game, mod)
    run(*tool, "away", "--when", "dy == 99")
    (mod / "obj").mkdir()
    (mod / "obj/stale.txt").write_text("old build")

    # Act
    run(*tool, "away", "--when", "dy == 1")
    (work / "Foreign").mkdir()
    (work / "Foreign/notes.txt").write_text("user file")
    refused = run(sys.executable, skill / "scripts/mod.py", "move", game, work / "Foreign", "away",
                  "--when", "dy == 1", success=False)

    # Assert
    code = (mod / "Gameplay.cs").read_text()
    assert "if (!(dy == 1))" in code and "dy == 99" not in code, code
    assert not (mod / "obj").exists()
    assert "empty" in refused, refused
    assert (work / "Foreign/notes.txt").read_text() == "user file"


def packaged_cli_should_build_a_standalone_genesis_project(work, cli):
    image = bytearray(1024)
    image[:8] = bytes.fromhex("00fffe00 00000200")
    image[0x100:0x110] = b"SEGA MEGA DRIVE "
    image[0x1f0] = ord("E")
    image[0x200:0x20c] = bytes.fromhex("1438 9000 5302 11c2 9000 60fe")
    rom = work / "sample.bin"
    rom.write_bytes(image)
    game = work / "Genesis sample"
    output = run(cli, rom, game, "Sample")
    assert "Genesis PAL" in output and "53203424" in output
    run(cli, "--target", "genesis", rom, game, success=False)
    analysis = json.loads(run(cli, "--target", "genesis", "analyze", rom))
    assert analysis["profile"]["masterClockHz"] == 53203424
    assert (game / "Recompiled/Rules/Amounts/AmountRules.cs").exists()
    run("dotnet", "build", game / "Sample.csproj", "-c", "Release", "-warnaserror")
    kit = work / "separate kit"
    shutil.copytree(game / "Contracts", kit)
    package = work / "package"
    run("dotnet", "build", kit / "Extra/Extra.csproj", "-c", "Release", "-o", package, "-warnaserror")
    assert {item.name for item in package.glob("*.dll")} == {"Extra.dll"}
    manifest = json.loads((package / "Extra.json").read_text())
    assert manifest["profiles"][hashlib.sha1(image).hexdigest()]["target"] == "amount.ram-FF9000.u8.subtract-1/1"
    assert image == rom.read_bytes()


def packaged_cli_should_build_and_run_a_standalone_playstation_project(work, cli):
    image = bytearray(24 * 2048)

    def record(offset, name, sector, length, flags):
        size = 33 + len(name) + (len(name) + 1) % 2
        image[offset] = size
        image[offset + 2:offset + 6] = sector.to_bytes(4, "little")
        image[offset + 10:offset + 14] = length.to_bytes(4, "little")
        image[offset + 25] = flags
        image[offset + 32] = len(name)
        image[offset + 33:offset + 33 + len(name)] = name
        return offset + size

    image[16 * 2048:16 * 2048 + 6] = b"\x01CD001"
    record(16 * 2048 + 156, b"\0", 20, 2048, 2)
    settings = b"BOOT = cdrom:\\GAME.EXE;1\r\n"
    following = record(20 * 2048, b"SYSTEM.CNF;1", 21, len(settings), 0)
    record(following, b"GAME.EXE;1", 22, 4096, 0)
    image[21 * 2048:21 * 2048 + len(settings)] = settings
    header = 22 * 2048
    image[header:header + 8] = b"PS-X EXE"
    for offset, value in ((16, 0x80010000), (24, 0x80010000), (28, 2048), (48, 0x801FFF00)):
        image[header + offset:header + offset + 4] = value.to_bytes(4, "little")
    code = (0x3C088002, 0x8D091000, 0, 0x25290001, 0xAD091000, 0x08004000, 0)
    for index, word in enumerate(code):
        image[header + 2048 + index * 4:header + 2052 + index * 4] = word.to_bytes(4, "little")
    disc = work / "sample disc.iso"
    disc.write_bytes(image)
    game = work / "PlayStation sample"
    run(cli, disc, game, "--trace", "60")
    assert "amount.ram-80021000.u32.add-1/1" in (game / "rules.tsv").read_text()
    assert (game / "map.txt").exists() and (game / "Contracts/Folder/command.release.sh").exists()
    run("dotnet", "build", game / "Game.csproj", "-c", "Release", "-warnaserror")
    output = run("dotnet", game / "bin/Release/net10.0/Game.dll", disc, "--frames", "60")
    assert "60 frames" in output
    assert image == disc.read_bytes()


def packaged_mods_should_change_and_restore_a_replay(work, skill, cli):
    image = bytearray(16 + 16384 + 8192)
    image[:6] = b"NES\x1a\x01\x01"
    image[16:27] = bytes.fromhex("a9 2a 85 02 a9 06 85 03 4c 08 80")
    image[16 + 0x3ffd] = 0x80
    rom = work / "sample.nes"
    rom.write_bytes(image)
    game = work / "test game"
    run(cli, rom, game, "--trace", "3")
    for extension in ("sh", "ps1"):
        assert (game / f"command.play-no-mods.{extension}").is_file()
    run(cli, rom, game, success=False)
    run("dotnet", "build", game / "Game.csproj", "-c", "Release", "-warnaserror")
    base = game / "bin/Release/net10.0"
    play = ("dotnet", base / "Game.dll", rom, "--record")
    baseline = work / "baseline"
    run(*play, baseline, "3")
    assert (baseline / "ram.bin").read_bytes()[2:4] == bytes([42, 6])
    mods = base / "mods"
    mods.mkdir()
    digest = hashlib.sha256(image).hexdigest()
    for name, profile in [("Decision", {"before": ["00002"], "settings": "42,3"}),
                          ("Follow", {"frame": True, "settings": "1,02,03"})]:
        source = skill / "templates" / name
        run("dotnet", "build", source / f"{name}.csproj", "-c", "Release", "-warnaserror")
        dll = mods / f"{name}.dll"
        shutil.copy(source / "bin/Release/net10.0" / dll.name, dll)
        manifest = {"contract": "nes.gameplay/1", "profiles": {digest: profile}}
        (mods / f"{name}.json").write_text(json.dumps(manifest))
        with (base / "trusted-mods.txt").open("a") as trust:
            print(hashlib.sha256(dll.read_bytes()).hexdigest(), file=trust)
    changed = work / "changed"
    run(*play, changed, "3")
    assert (changed / "ram.bin").read_bytes()[2:4] == bytes([3, 6])
    assert [line.split()[-1] for line in (changed / "frames.log").read_text().splitlines()] == ["00", "80", "80"]
    inspect = (sys.executable, skill / "scripts/inspect_game.py")
    assert json.loads(run(*inspect, "diff", baseline, changed, "2")) == {"0002": [42, 3]}
    hits = json.loads(run(*inspect, "ram", game, "02"))
    assert [int(row["PRG"], 16) for row in hits] == [2]
    assert json.loads(run(*inspect, "prg", game, "02"))["instructions"] == hits
    restored = work / "restored"
    run(*play, restored, "3", "--no-mods")
    for item in baseline.iterdir():
        assert item.read_bytes() == (restored / item.name).read_bytes()
    assert image == rom.read_bytes()


if __name__ == "__main__":
    folder = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory() as temporary:
        scratch = Path(temporary).resolve()
        bundle = release_should_ship_two_clis_and_a_portable_skill(folder, scratch)
        kit_should_turn_the_rom_in_its_folder_into_a_ready_game_and_point_agents_to_the_skill(folder, scratch)
        subprocess.run([sys.executable, Path(__file__).with_name("skill_checks.py"), bundle], check=True)
        tool = installer_should_reject_damage_and_overwrites(folder, scratch, bundle)
        ram_lookup_should_find_indexed_and_indirect_sites(scratch, bundle)
        scan_should_find_a_transient_actor_change_missed_by_a_single_frame_diff(scratch, bundle)
        compare_should_locate_first_differences_and_require_exact_undo(scratch, bundle)
        if sys.platform.startswith("linux"):
            example_actor_window_should_keep_current_input_and_ignore_future_changes(scratch, bundle, tool)
            example_table_should_find_the_value_edit_a_copy_and_check_the_change(scratch, bundle, tool)
            example_table_edit_should_change_live_data_and_restore_clean_replay(scratch, bundle, tool)
            typed_mod_should_use_only_offered_targets_and_test_in_a_fresh_copy(scratch, bundle, tool)
            action_table_should_show_both_inputs_for_observed_positions(scratch, bundle, tool)
            action_list_should_show_sample_and_build_one_method_from_command(scratch, bundle, tool)
            action_conditions_should_set_direction_and_keep_unmatched_inputs(scratch, bundle, tool)
            action_move_should_use_one_condition_with_both_sides_and_ties(scratch, bundle, tool)
            action_preview_should_print_one_runnable_command_and_only_movement_data(scratch, bundle, tool)
            move_should_report_which_observed_choices_the_condition_changes(scratch, bundle, tool)
            move_should_replace_its_own_mod_files_when_run_again(scratch, bundle, tool)
            list_should_filter_number_targets_by_current_value(scratch, bundle, tool)
            skill_example_should_build_change_pixels_and_restore_all_recordings(scratch, bundle, tool)
            example_motion_should_find_speed_table_and_change_one_actor_type(scratch, bundle, tool)
            speed_search_should_measure_each_table_byte_and_rank_the_requested_actor_first(scratch, bundle, tool)
        packaged_cli_should_build_a_standalone_genesis_project(scratch, tool)
        packaged_cli_should_build_and_run_a_standalone_playstation_project(scratch, tool)
        packaged_mods_should_change_and_restore_a_replay(scratch, bundle, tool)
    print("Verified release archives, installer, Genesis and PlayStation builds, traced NES game, both mods, lookups and restored replay.")
