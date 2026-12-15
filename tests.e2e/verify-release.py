import hashlib
import json
from pathlib import Path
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


def cli_should_include_instructions_for_the_extracted_archive(archive):
    guide = archive.read("README.md").decode("utf-8")
    assert "./nes-recompile " in guide
    assert "nes-recompile.exe" in guide


def release_should_ship_two_clis_and_a_portable_skill(release, work):
    names = {f"nes-recompiler-{suffix}.zip" for suffix in ("linux-x64", "win-x64", "skill")}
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
            assert not any(item.lower().endswith((".nes", ".sav", ".pcm", ".bin", ".pdb", "trusted-mods.txt",
                                                  "command.release.settings")) for item in entries)
            if name.endswith("skill.zip"):
                assert all(item.startswith("nes-recompiler/") for item in entries)
                assert not any(item.endswith((".dll", ".exe")) for item in entries)
                archive.extractall(work)
                assert "nes-recompiler/templates/command.release.sh" in entries
                for reference in ("investigate", "mods", "graphics", "verification"):
                    assert f"nes-recompiler/references/{reference}.md" in entries
            else:
                assert {"genesis-recompile.dll", "Recompiler.Core.dll", "Retro.Modding.dll"} <= set(entries)
                cli_should_ship_both_no_mods_launchers(entries)
                cli_should_include_instructions_for_the_extracted_archive(archive)
                assert "Templates/Host/GameMods.cs" in entries and "Templates/Runtime/GameplayHooks.cs" in entries
                assert {"LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT", "Roslyn-ThirdPartyNotices.rtf"} <= set(entries)
                if name.endswith("win-x64.zip"):
                    assert archive.read("nes-recompile.exe").startswith(b"MZ")
                    assert "coreclr.dll" in entries
                else:
                    assert archive.read("nes-recompile").startswith(b"\x7fELF")
                    assert "libcoreclr.so" in entries
    return work / "nes-recompiler"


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
    assert version == (Path(__file__).resolve().parents[1] / "skills/nes-recompiler/VERSION").read_text().strip()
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
        tool = installer_should_reject_damage_and_overwrites(folder, scratch, bundle)
        ram_lookup_should_find_indexed_and_indirect_sites(scratch, bundle)
        packaged_cli_should_build_a_standalone_genesis_project(scratch, tool)
        packaged_mods_should_change_and_restore_a_replay(scratch, bundle, tool)
    print("Verified release archives, installer, Genesis build, traced NES game, both mods, lookups and restored replay.")
