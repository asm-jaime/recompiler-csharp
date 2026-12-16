import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile


def run(*command, success=True):
    result = subprocess.run([sys.executable, *command], capture_output=True, text=True)
    if (result.returncode == 0) != success:
        raise RuntimeError(f"{command}\n{result.stdout}\n{result.stderr}")
    return result.stdout + result.stderr


def game_map_should_link_live_ram_to_executed_code_rule_table_and_caller(root, scripts):
    game = root / "tiny"
    game.mkdir()
    (game / "fields.tsv").write_text("Address\tWritersPRG\tReadersPRG\n0042\t01231:4\t01234:2\n")
    (game / "instructions.tsv").write_text(
        "CPU\tPRG\tOperation\tMode\tOperand\tMethod\tSource\n"
        "9231\t01231\tStoreAccumulator\tAbsoluteX\t0040\tTick\tRecompiled/Tick.cs:11\n"
        "9234\t01234\tLoadX\tAbsolute\t0042\tTick\tRecompiled/Tick.cs:13\n"
        "9237\t01237\tStoreX\tAbsolute\t4002\tTick\tRecompiled/Tick.cs:14\n"
        "8231\t00231\tCall\tAbsolute\t9231\tLoop\tRecompiled/Loop.cs:8\n")
    (game / "input.tsv").write_text("Button\tAddress\tFirstDifference\nA\t0042\t10\n")
    (game / "transfers.tsv").write_text("SourcePRG\tTargetPRG\tOperation\n00231\t01231\tCall\n")
    (game / "recovery.tsv").write_text("PRG\tBinding\tDetail\tVisits\n01231\tRule\tSwitch.Step\t4\n")
    (game / "tables.tsv").write_text(
        "PRG\tTable\tAlsoInstructionByte\tReaderPRG\n01001\tTable_01000\tTrue\t01234\n")
    (game / "Recompiled/Data").mkdir(parents=True)
    (game / "Recompiled/Data/Rom_01.cs").write_text("ReadOnlySpan<byte> Table_01000 = [0,1];")
    (game / "Rules/Switch").mkdir(parents=True)
    for index in range(5):
        (game / f"Rules/Switch/Other{index}.cs").write_text("public int Extra() => 1;")
    (game / "Rules/Switch/Step.cs").write_text("public int Step() => 1;")
    tool = (scripts / "find.py", game)
    assert "fields.tsv" in run(*tool)
    field = run(*tool, "ram", "42")
    for value in ("01231", "9231", "Recompiled/Tick.cs:11", "Rules/Switch/Step.cs", "01234"):
        assert value in field, field
    code = run(*tool, "code", "1231")
    assert "0042" in code and "00231" in code and "Recompiled/Loop.cs:8" in code, code
    data = run(*tool, "table", "1001")
    assert "Rom_01.cs" in data and "01234" in data and "instruction" in data.lower(), data
    assert "0042" in run(*tool, "button", "A")
    assert "01237" in run(*tool, "sound")
    assert "trace" in run(*tool, "ram", "55").lower()


def table_lookup_should_show_the_generated_byte_at_the_requested_offset(root, scripts):
    game = root / "speeds"
    data = game / "Recompiled/Data"
    data.mkdir(parents=True)
    (game / "tables.tsv").write_text("PRG\tTable\tAlsoInstructionByte\tReaderPRG\n00101\tTable_00100\tFalse\t00094\n")
    (data / "Rom_00.cs").write_text("ReadOnlySpan<byte> Table_00100 =\n[\n    0x01, 0x02,\n];")
    result = run(scripts / "find.py", game, "table", "00101")
    assert "value=02" in result, result


def flow_should_follow_indexed_fields_to_table_readers_and_stop_at_unrelated_code(root, scripts):
    game = root / "flow"
    game.mkdir()
    (game / "fields.tsv").write_text(
        "Address\tWritersPRG\tReadersPRG\n0042\t0100C:5\t01008:5\n0322\t02005:2\t0100A:5\n")
    (game / "instructions.tsv").write_text(
        "CPU\tPRG\tOperation\tMode\tOperand\tMethod\tSource\n"
        "9005\t01005\tLoadAccumulator\tAbsoluteX\t0700\tOther\tOther.cs:9\n"
        "9008\t01008\tLoadAccumulator\tZeroPageX\t0040\tStep\tStep.cs:10\n"
        "900A\t0100A\tAddWithCarry\tAbsoluteX\t0320\tStep\tStep.cs:11\n"
        "900C\t0100C\tStoreAccumulator\tZeroPageX\t0040\tStep\tStep.cs:12\n"
        "A002\t02002\tLoadAccumulator\tAbsoluteY\tB700\tCap\tCap.cs:30\n"
        "A005\t02005\tStoreAccumulator\tAbsoluteX\t0320\tCap\tCap.cs:31\n")
    (game / "tables.tsv").write_text("PRG\tTable\tAlsoInstructionByte\tReaderPRG\n03703\tTable_03703\tFalse\t02002\n")
    result = run(scripts / "flow.py", game, "42")
    for term in ("0100C", "Step.cs:12", "X=02", "0322", "02005", "02002", "03703", "Cap.cs:31"):
        assert term in result, result
    assert "0700" not in result and "Other" not in result


def code_lookup_should_distinguish_mirrors_and_unobserved_candidates(root, scripts):
    game = root / "second-input"
    source = game / "Recompiled/Unresolved/Bank_03.cs"
    source.parent.mkdir(parents=True)
    (game / "unresolved.tsv").write_text("CPU\tPRG\tOperation\n\t00190\tIncrement\n")
    source.write_text("case 0x8190: machine.RequireMapping(0x0190, 0x0191); break;\n"
                      "case 0xC190: machine.RequireMapping(0x0190, 0x0191); break;\n"
                      "case 0xC190: machine.RequireMapping(0x4190, 0x4191); break;\n")
    command = (scripts / "find.py", game, "code", "190")
    output = run(*command)
    assert "candidate" in output and "8190" in output and "C190" in output, output
    exact = run(*command, "--cpu", "C190")
    assert "Bank_03.cs:2" in exact and "8190" not in exact and "4190" not in exact, exact


def sprite_lookup_should_show_shared_tile_uses_and_ram_sources(root, scripts):
    game = root / "art"
    (game / "resources/graphics").mkdir(parents=True)
    (game / "resources/graphics/uses.tsv").write_text(
        "Frame\tObject\tX\tY\tLayer\tSource\tVisiblePixels\n"
        "35\t2\t40\t12\tSprite\tchr-006+010\t24\n"
        "41\t7\t11\t12\tSprite\tchr-006+010\t10\n"
        "41\t-1\t18\t22\tBackground\tchr-006+010\t22\n")
    (game / "sprites.tsv").write_text("Slot\tComponent\tSource\tBuffer\tUploadPRG\n2\tX\t004F\t020B\t00321\n")
    output = run(scripts / "find.py", game, "slot", "2")
    assert "004F" in output and "020B" in output and "chr-006+010" in output, output
    tile = run(scripts / "find.py", game, "tile", "chr-006+010")
    assert "Background" in tile and "Sprite" in tile and "chr-006.png" in tile, tile
    assert "slot=7" in tile and "8,0" in tile, tile


def actor_search_should_join_moving_slots_to_ram_without_counting_copies_or_idle_slots(root, scripts):
    game = root / "actors"
    game.mkdir()
    (game / "sprites.tsv").write_text(
        "Slot\tComponent\tBuffer\tSource\tUploadPRG\n"
        "2\tY\t0208\t0208\t0001A\n3\tY\t020C\t020C\t0001A\n4\tY\t0210\t0210\t0001A\n")
    (game / "fields.tsv").write_text("Address\tWritersPRG\tReadersPRG\n004F\t00010:4\t00015:4\n")
    (game / "objects.tsv").write_text("Entries\tStride\tFields\n2\t1\t004F,0056\n")
    ram = bytearray(2048 * 8)
    for frame in range(8):
        for index in (0, 1):
            value = 80 - frame + 10 * index
            ram[frame * 2048 + 0x4F + index] = value
            ram[frame * 2048 + 0x208 + 4 * index] = value
            ram[frame * 2048 + 0x0240 + index] = value
    (game / "ram.bin").write_bytes(ram)
    call = (scripts / "actors.py", game, game, "2", "7", "Y")
    result = run(*call)
    for term in ("slot=2", "slot=3", "ram 004F", "ram 0050", "00010", "004F+1", "79->74"):
        assert term in result, result
    for term in ("slot=4", "ram 0208", "ram 0240"):
        assert term not in result, result
    run(scripts / "actors.py", game, game, "2", "9", "X", success=False)


def actor_search_should_ignore_hidden_sprite_frames_and_report_support(root, scripts):
    game = root / "flicker"
    game.mkdir()
    (game / "sprites.tsv").write_text("Slot\tComponent\tBuffer\n2\tY\t0208\n2\tX\t020B\n")
    ram = bytearray(2048 * 8)
    for frame in range(8):
        start = frame * 2048
        ram[start + 5] = 90 - frame
        ram[start + 6] = 40 + frame
        ram[start + 520] = 240 if frame % 2 else 90 - frame
        ram[start + 523] = 0 if frame % 2 else 40 + frame
    (game / "ram.bin").write_bytes(ram)
    call = (scripts / "actors.py", game, game, "1", "8")
    for axis, field in (("Y", "0005"), ("X", "0006")):
        result = run(*call, axis)
        assert "4/8" in result and f"ram {field}" in result, result


def actor_search_should_summarize_many_sprite_slots_by_ram_address(root, scripts):
    # Arrange
    game = root / "tiled actors"
    game.mkdir()
    rows = "".join(f"{slot}\tY\t{0x200 + 4 * slot:04X}\n" for slot in range(2, 14))
    (game / "sprites.tsv").write_text("Slot\tComponent\tBuffer\n" + rows)
    (game / "fields.tsv").write_text("Address\tWritersPRG\tReadersPRG\n009C\t02BAF:9\t\n009D\t02BAF:9\t\n")
    (game / "objects.tsv").write_text("Entries\tStride\tFields\n3\t1\t009C\n")
    ram = bytearray(2048 * 8)
    for frame in range(8):
        start = frame * 2048
        ram[start + 0x9C] = 90 - frame
        ram[start + 0x9D] = 150 - 2 * frame
        for slot in range(2, 14):
            ram[start + 0x200 + 4 * slot] = ram[start + 0x9C + slot % 2]
    (game / "ram.bin").write_bytes(ram)

    # Act
    result = run(scripts / "actors.py", game, game, "1", "8", "Y")

    # Assert
    summary = result.split("Details")[0]
    assert "ram 009C group 009C+0 Y 90->83 sprite slots 2,4,6,8,10,12 writers 02BAF" in summary, result
    assert "ram 009D group 009C+1 Y 150->136 sprite slots 3,5,7,9,11,13 writers 02BAF" in summary, result
    assert len(summary.splitlines()) <= 6, result


def package_should_zip_the_built_dll_and_profile_without_bash_or_zip(root, scripts):
    # Arrange
    if os.name == "nt":
        return
    tools = root / "only dotnet"
    tools.mkdir()
    fake = tools / "dotnet"
    fake.write_text('#!/bin/sh\nwhile [ "$1" != "-o" ]; do shift; done\nprintf built > "$2/Step.dll"\n')
    fake.chmod(0o755)
    mod = root / "packaged mod"
    mod.mkdir()
    (mod / "Step.csproj").write_text("<Project />")
    (mod / "Step.json").write_text('{"profiles": {"abc": {"targets": {}}}}')
    code = f"import sys; sys.path.insert(0, {str(scripts)!r}); import trial; print(trial.package(__import__('pathlib').Path({str(mod)!r}), 'abc')[0])"

    # Act
    result = subprocess.run([sys.executable, "-c", code], capture_output=True, text=True,
                            env=dict(os.environ, PATH=str(tools)))

    # Assert
    assert result.returncode == 0, result.stdout + result.stderr
    assert "Step" in result.stdout
    with zipfile.ZipFile(mod / "artifacts/Step.zip") as archive:
        assert sorted(archive.namelist()) == ["Step.dll", "Step.json"]
        assert archive.read("Step.dll") == b"built"


def scripts_should_find_dotnet_in_the_user_folder_when_it_is_not_on_path(root, scripts):
    # Arrange
    home = root / "home with dotnet"
    folder = home / ".dotnet"
    folder.mkdir(parents=True)
    name = "dotnet.exe" if os.name == "nt" else "dotnet"
    (folder / name).write_text("")
    (folder / name).chmod(0o755)
    empty = root / "empty path"
    empty.mkdir()
    code = (f"import sys, shutil, os; sys.path.insert(0, {str(scripts)!r}); import inspect_game; "
            "print(shutil.which('dotnet')); print(os.environ['DOTNET_ROOT'])")
    environment = dict(os.environ, PATH=str(empty), HOME=str(home), USERPROFILE=str(home), LOCALAPPDATA=str(empty))

    # Act
    result = subprocess.run([sys.executable, "-c", code], capture_output=True, text=True, env=environment)

    # Assert
    assert result.returncode == 0, result.stdout + result.stderr
    found, root_folder = result.stdout.splitlines()
    assert Path(found).parent == folder and Path(root_folder) == folder, result.stdout


def tiles_should_require_exact_layer_offsets_and_eight_rows_of_four_inks(root, scripts):
    spec = root / "tiles.txt"
    key = "sprites chr-003+020"
    line = key + " 00012321" * 8
    tool = (scripts / "tiles.py", spec)
    for bad in (line.replace("sprites", "../bad"), line.replace("020", "021"),
                line.replace("020", "400"), line[:-1], line + "\n" + line, line.replace("1", "4")):
        spec.write_text(bad)
        run(*tool, success=False)
    spec.write_text(line)
    assert "chr-003.png 16 0" in run(*tool)


def replay_should_locate_events_and_reject_false_effect_or_broken_controls(root, scripts):
    before, after = root / "before", root / "after"
    for folder in (before, after):
        folder.mkdir()
        (folder / "ram.bin").write_bytes(bytes(4095) + bytes([folder == after]))
        (folder / "pixels.bin").write_bytes(bytes(2 * 256 * 240))
        (folder / "audio.pcm").write_bytes(bytes(2))
        (folder / "events.log").write_text("5 Write 4002 10\n10 Read 4015 FF\n11 Write 4002 11\n")
        (folder / "frames.log").write_text("1 10 A\n2 20 B\n")
    tool = scripts / "proof.py"
    events = run(tool, "events", before, "2", "2", "4000", "400F")
    assert "4002 11" in events and "4002 10" not in events and "4015" not in events
    proof = (tool, "compare", before, after)
    run(*proof, "--change", "ram", "--keep", "audio", "events", "--ram", "2:7ff:00:01", "1:7ff:00:00")
    for flags in (["--same"], ["--change", "pixels"], ["--change", "ram", "--keep", "ram"],
                  ["--change", "pixels", "--change", "ram"],
                  ["--change", "ram", "--keep", "ram", "--keep", "frames"],
                  ["--change", "ram", "--ram", "2:7ff:00:02", "--ram", "1:7ff:00:00"],
                  ["--change", "ram", "--ram", "2:7ff:00:02"]):
        run(*proof, *flags, success=False)


def copy_should_guard_table_bytes_and_keep_original_and_local_state_separate(root, scripts):
    game = root / "source"
    data = game / "Recompiled/Data"
    data.mkdir(parents=True)
    (game / "Game.csproj").touch()
    (game / "rom.nes").write_bytes(bytes(32))
    (game / "trusted-mods.txt").write_text("test")
    (game / "slot.sav").touch()
    (game / "bin").mkdir()
    (game / "tables.tsv").write_text(
        "PRG\tTable\tAlsoInstructionByte\tReaderPRG\n"
        "002AC\tTable_002AC\tTrue\t00025\n002AD\tTable_002AC\tFalse\t00027\n")
    source = data / "Rom_00.cs"
    original = b"ReadOnlySpan<byte> Table_002AC =\r\n[0x10, 0x16,];\r\n"
    source.write_bytes(original)
    hit = run(scripts / "find.py", game, "value", "16")
    assert "002AD" in hit and "00027" in hit and "Table_002AC" in hit, hit
    work = root / "copy"
    copy = (scripts / "edit.py", "copy", game, work)
    for bad in ("002AC:10:11", "002AE:10:11", "002AD:10:11", "002AD:16:FF0"):
        run(*copy, "--table", bad, success=False)
        assert not work.exists()
    run(*copy, "--table", "002AD:16:A8")
    assert (work / source.relative_to(game)).read_bytes() == original.replace(b"0x16", b"0xA8")
    assert source.read_bytes() == original
    assert not any((work / p).exists() for p in ["bin", "slot.sav", "trusted-mods.txt"])
    run(*copy, success=False)
    run(scripts / "edit.py", "copy", game, game / "bad", success=False)


if __name__ == "__main__":
    scripts = Path(sys.argv[1]).resolve() / "scripts"
    with tempfile.TemporaryDirectory() as temp:
        for check in (game_map_should_link_live_ram_to_executed_code_rule_table_and_caller,
                      table_lookup_should_show_the_generated_byte_at_the_requested_offset,
                      flow_should_follow_indexed_fields_to_table_readers_and_stop_at_unrelated_code,
                      code_lookup_should_distinguish_mirrors_and_unobserved_candidates,
                      sprite_lookup_should_show_shared_tile_uses_and_ram_sources,
                      actor_search_should_join_moving_slots_to_ram_without_counting_copies_or_idle_slots,
                      actor_search_should_ignore_hidden_sprite_frames_and_report_support,
                      actor_search_should_summarize_many_sprite_slots_by_ram_address,
                      package_should_zip_the_built_dll_and_profile_without_bash_or_zip,
                      scripts_should_find_dotnet_in_the_user_folder_when_it_is_not_on_path,
                      tiles_should_require_exact_layer_offsets_and_eight_rows_of_four_inks,
                      replay_should_locate_events_and_reject_false_effect_or_broken_controls,
                      copy_should_guard_table_bytes_and_keep_original_and_local_state_separate):
            print(check.__name__, flush=True)
            check(Path(temp), scripts)
