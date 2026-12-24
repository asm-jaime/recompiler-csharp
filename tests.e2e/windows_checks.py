import importlib.util
import inspect
from pathlib import Path
import sys
import tempfile
import traceback


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), Path(__file__).with_name(f"{name}.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def report(name, text):
    print(f"::error title={name}::" + text.replace("%", "%25").replace("\r", "").replace("\n", "%0A")[-6000:],
          flush=True)


def attempt(name, call):
    print(name, flush=True)
    try:
        call()
        return 0
    except BaseException:
        report(name, traceback.format_exc())
        return 1


if __name__ == "__main__":
    release = Path(sys.argv[1]).resolve()
    verify = load("verify-release")
    checks = load("skill_checks")
    failures = 0
    with tempfile.TemporaryDirectory() as temporary:
        scratch = Path(temporary).resolve()
        bundle = verify.release_should_ship_two_clis_and_a_portable_skill(release, scratch)
        folder = scratch / "kit"
        folder.mkdir()
        failures += attempt("kit_should_turn_the_rom_in_its_folder_into_a_ready_game_and_point_agents_to_the_skill",
                            lambda: verify.kit_should_turn_the_rom_in_its_folder_into_a_ready_game_and_point_agents_to_the_skill(
                                release, folder))
        scripts = bundle / "scripts"
        for name, function in inspect.getmembers(checks, inspect.isfunction):
            if "_should_" in name and function.__module__ == checks.__name__:
                folder = scratch / name
                folder.mkdir()
                failures += attempt(name, lambda: function(folder, scripts))
        tool = verify.installer_should_reject_damage_and_overwrites(release, scratch, bundle)
        for function in (verify.ram_lookup_should_find_indexed_and_indirect_sites,
                         verify.scan_should_find_a_transient_actor_change_missed_by_a_single_frame_diff,
                         verify.compare_should_locate_first_differences_and_require_exact_undo):
            folder = scratch / function.__name__
            folder.mkdir()
            failures += attempt(function.__name__, lambda: function(folder, bundle))
        for function in (verify.packaged_cli_should_build_a_standalone_genesis_project,
                         verify.packaged_cli_should_build_and_run_a_standalone_playstation_project):
            folder = scratch / function.__name__
            folder.mkdir()
            failures += attempt(function.__name__, lambda: function(folder, tool))
        folder = scratch / "packaged_mods"
        folder.mkdir()
        failures += attempt("packaged_mods_should_change_and_restore_a_replay",
                            lambda: verify.packaged_mods_should_change_and_restore_a_replay(folder, bundle, tool))
    print(failures, "failed checks")
    sys.exit(1 if failures else 0)
