import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import shlex
import shutil
from textwrap import indent

from actions import sample


methods = {
    "horizontal-action": ("Replace", "HorizontalAction ChooseAction(ActionChoice choice)", "choice.Original"),
    "horizontal": ("Restrict", "bool CanCommitHorizontal(Actor actor, Position target)", "true"),
    "cell": ("Restrict", "bool CanEnterCell(Position current, Direction request)", "true"),
    "amount": ("Replace", "uint Replace(uint original)", "original"),
    "pair": ("Replace", "uint Replace(uint original)", "original"),
}


def targets(game):
    if not (game / "Contracts/Retro.Modding.dll").is_file():
        return {}
    result = {}
    for name in ("Gameplay/README.txt", "Rules/README.txt", "Rules/Amounts/AmountRules.cs"):
        source = game / name
        if source.is_file():
            for target in re.findall(r"\b[\w-]+\.ram-[\w.-]+/1\b", source.read_text(encoding="utf-8")):
                kind = target.split(".")[0]
                if kind in methods:
                    result[target] = methods[kind]
    return result


def direction_rule(left, right, when=None):
    lines = ["int dx = choice.Entry.X - choice.Other.X;", "int dy = choice.Entry.Y - choice.Other.Y;"]
    if when is not None:
        lines.extend([f"if (!({when}))", "{", "    return choice.Original;", "}"])
    if "otherIs" in f"{left} {right}":
        lines.extend(["bool otherIsRight = choice.Other.X > choice.Entry.X;",
                      "bool otherIsLeft = choice.Other.X < choice.Entry.X;"])
    for condition, result in ((left, "DecreaseX"), (right, "IncreaseX")):
        if condition is not None:
            lines.extend([f"if ({condition})", "{", f"    return HorizontalAction.{result};", "}"])
    return "\n".join([*lines, "return choice.Original;"])


allowed_names = {"dx", "dy", "slot", "ex", "ey", "ox", "oy", "abs", "and", "or", "not", "True", "False"}


def condition_test(text):
    expression = text
    for source, replacement in (("Math.Abs", "abs"), ("choice.Slot", "slot"), ("choice.Entry.X", "ex"),
                                ("choice.Entry.Y", "ey"), ("choice.Other.X", "ox"), ("choice.Other.Y", "oy"),
                                ("&&", " and "), ("||", " or "), ("true", "True"), ("false", "False")):
        expression = expression.replace(source, replacement)
    expression = re.sub(r"!(?!=)", " not ", expression)
    unknown = set(re.findall(r"[A-Za-z_]\w*", expression)) - allowed_names
    if unknown:
        raise ValueError(", ".join(sorted(unknown)))
    code = compile(expression, "condition", "eval")
    return lambda values: bool(eval(code, {"__builtins__": {}, "abs": abs}, values))


def observed_choices(game):
    path = game / "choices.tsv"
    if not path.exists():
        return []
    found = {}
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            keys = ("Index", "EntryX", "EntryY", "OtherX", "OtherY")
            effect = row.get("PossibleEffect", "")
            if effect not in ("DecreaseX", "IncreaseX") or not all(row.get(key, "").isdigit() for key in keys):
                continue
            slot, x, y, other_x, other_y = [int(row[key]) for key in keys]
            found.setdefault((slot, x, y, other_x, other_y, effect), row.get("Frame", "?"))
    return [(frame, *key) for key, frame in found.items()]


def shared_other(game):
    path = game / "choices.tsv"
    if not path.exists():
        return False
    frames = {}
    slots = set()
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            frames.setdefault(row.get("Frame"), set()).add((row.get("OtherX"), row.get("OtherY")))
            slots.add(row.get("Index"))
    return len(slots) > 1 and bool(frames) and all(len(others) == 1 for others in frames.values())


def moved(direction, dx, original):
    match direction:
        case "left":
            return "DecreaseX"
        case "right":
            return "IncreaseX"
        case "toward" if dx > 0:
            return "DecreaseX"
        case "toward" if dx < 0:
            return "IncreaseX"
        case "away" if dx < 0:
            return "DecreaseX"
        case "away" if dx > 0:
            return "IncreaseX"
        case _:
            return original


def check_condition(game, direction, when):
    rows = observed_choices(game)
    if not rows:
        print("No observed choices to check. trial.py will test the mod.")
        return
    try:
        test = condition_test(when)
    except (ValueError, SyntaxError) as error:
        print(f"Could not check this condition here ({error}). trial.py will test the mod.")
        return
    changed = []
    kept = []
    spans = ([], [])
    for frame, slot, x, y, other_x, other_y, original in rows:
        dx = x - other_x
        dy = y - other_y
        values = dict(dx=dx, dy=dy, slot=slot, ex=x, ey=y, ox=other_x, oy=other_y)
        result = original
        if test(values):
            result = moved(direction, dx, original)
        line = f"{frame} {slot} {x},{y} {other_x},{other_y} {dx} {dy} {original} -> {result}"
        if result == original:
            kept.append((abs(dx) + abs(dy), line))
        else:
            changed.append(line)
            spans[0].append(dx)
            spans[1].append(dy)
    if not changed:
        print(f"Check: your condition changes none of the {len(rows)} observed choices.")
        print("This mod would do nothing on the recorded input. Pick a condition that is true")
        print("for the rows you want to change. Run move without DIRECTION to see the rows again.")
        print("Then run move again with the same mod folder. It replaces the generated files.")
        return
    print(f"Check: this rule changes {len(changed)} of {len(rows)} observed choices.")
    print(f"Changed rows have dx from {min(spans[0])} to {max(spans[0])} and dy from {min(spans[1])} to {max(spans[1])}.")
    print("Frame Slot Entry Other dx dy Original -> New")
    print(*changed[:8], sep="\n")
    print("Closest unchanged choices")
    print(*[line for _, line in sorted(kept)[:4]], sep="\n")
    print("Compare both lists with the request before testing. Do not edit Gameplay.cs by hand.")
    print("If a list is wrong, run move again with the same mod folder and a new condition.")


def preview(game, mod, actions):
    command = shlex.join(["python3", str(Path(__file__).resolve()), "move", str(game), str(mod)])
    if len(actions) > 1:
        command += " --target ID"
    print("Entry moves. Other = reference. dx = Entry.X - Other.X. dy = Entry.Y - Other.Y.")
    if any((game / "Rules").glob("*/ActionStep.cs")):
        print("Units = cells.")
    if shared_other(game):
        print("Other is the same position for every slot in each frame. It is probably the player.")
    if (game / "choices.tsv").exists():
        print("Frame Slot Entry Other Result dx dy")
        for (slot, x, y, ox, oy), frame, result in sample(game):
            print(frame, slot, f"{x},{y}", f"{ox},{oy}", result, x - ox, y - oy)
    print("DIRECTION = left | right | toward | away. Script handles both sides.")
    print("CONDITION = one C# test. Use dx, dy, Math.Abs(), &&, ||, ==. False keeps input.")
    print(f"{command} DIRECTION --when 'CONDITION'")


def move(args, offered):
    actions = [key for key in offered if key.startswith("horizontal-action.")]
    if not actions:
        raise SystemExit("No horizontal action. Use list.")
    if args.direction is None and args.when is None:
        print(*actions, sep="\n")
        preview(args.game, args.mod, actions)
        return
    if args.direction is None or not args.when:
        raise SystemExit("Supply both DIRECTION and --when 'CONDITION'.")
    if args.target is None and len(actions) == 1:
        args.target = actions[0]
    if args.target not in actions:
        raise SystemExit("Choose --target from " + ", ".join(actions))
    conditions = {
        "left": (args.when, None),
        "right": (None, args.when),
        "toward": ("otherIsLeft", "otherIsRight", args.when),
        "away": ("otherIsRight", "otherIsLeft", args.when),
    }[args.direction]
    args.body = direction_rule(*conditions)
    folder = create(args, offered, announce=False, replace=True)
    check_condition(args.game, args.direction, args.when)
    next_step(args.game, folder)


def generated(folder, name):
    files = {"Gameplay.cs", f"{name}.json", f"{name}.csproj", "Retro.Modding.dll", "command.release.sh",
             "command.release.settings"}
    folders = {"bin", "obj", "artifacts"}
    return all((path.is_file() and path.name in files) or (path.is_dir() and path.name in folders)
               for path in folder.iterdir())


def create(args, offered, announce=True, replace=False):
    if args.target not in offered:
        raise SystemExit("Unknown target. Copy one from list.")
    operation, method, expression = offered[args.target]
    if args.left_if is not None or args.right_if is not None:
        if not args.target.startswith("horizontal-action.") or args.body is not None or args.value is not None:
            raise SystemExit("Use direction conditions alone on a horizontal-action target.")
        args.body = direction_rule(args.left_if, args.right_if)
    if args.value is not None:
        if expression != "original" or not 0 <= args.value <= 255:
            raise SystemExit("--value needs a numeric target and a byte 0..255")
        expression = str(args.value)
    folder = args.mod.resolve()
    if folder.is_relative_to(args.game.resolve()):
        raise SystemExit("Keep the mod outside the game.")
    name = args.name or folder.name
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", name):
        raise SystemExit("Use --name with a letter, then letters, digits or underscores.")
    if folder.exists() and (not folder.is_dir() or any(folder.iterdir())):
        if not replace or not folder.is_dir() or not generated(folder, name):
            raise SystemExit(f"{folder} is not empty. Use a new empty folder such as {folder / 'try2'}.")
        for path in ("bin", "obj", "artifacts"):
            shutil.rmtree(folder / path, ignore_errors=True)
    digest = hashlib.sha256((args.game / "rom.nes").read_bytes()).hexdigest()
    manifest = dict(contract="retro.gameplay/1", id=name, operation=operation,
                    profiles={digest: dict(target=args.target, settings="")})
    folder.mkdir(parents=True, exist_ok=True)
    shutil.copy(args.game / "Contracts/Retro.Modding.dll", folder)
    shutil.copy(Path(__file__).resolve().parents[1] / "templates/command.release.sh", folder)
    (folder / f"{name}.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    (folder / f"{name}.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Retro.Modding" HintPath="Retro.Modding.dll" Private="false" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    body = args.body or f"return {expression};"
    (folder / "Gameplay.cs").write_text(f"""using System;
using Retro.Modding;

public sealed class Gameplay : Modifier
{{
    public Gameplay(string settings)
    {{
    }}

    public override {method}
    {{
{indent(body, '        ')}
    }}
}}
""", encoding="utf-8")
    print(f"{name} {operation} {args.target}\n{folder / 'Gameplay.cs'}")
    if args.value is None and not args.body:
        print("No change yet. Edit this method only.")
    if announce:
        next_step(args.game, folder)
    return folder


def next_step(game, folder):
    print("Review Gameplay.cs. With test approval run")
    print(f'python3 "{Path(__file__).with_name("trial.py")}" "{game}" "{folder}" scratch/run1 --approve-test')


def number_of(target):
    found = re.search(r"\.(?:add|subtract|value)-(\d+)/1$", target)
    if found is None:
        return None
    return int(found.group(1))


def list_numbers(game, offered, mod, number):
    matches = [target for target in offered if number_of(target) == number]
    if not matches:
        print(f"No number target uses {number}. Run list without --number to see all targets.")
        return
    print(f"Targets whose number is {number}. Pick the one the request is about.")
    for target in matches:
        print(target, offered[target][1])
    command = shlex.join(["python3", str(Path(__file__).resolve()), "new", str(game), str(mod)])
    print(f"{command} ID --value N")
    print("After trial, check that a RAM byte changed from the old number to the new one.")


def list_targets(game, offered, mod):
    for target, (operation, method, _) in offered.items():
        print(target, operation, method)
    if not offered:
        print("No typed targets found. Read gameplay-mods.txt and references/mods.md.")
        return
    actions = [key for key in offered if key.startswith("horizontal-action.")]
    if actions:
        preview(game, mod, actions)
    command = shlex.join(["python3", str(Path(__file__).resolve()), "new", str(game), str(mod)])
    print("Replace conditions with C# tests. Use &&, ||, ==, Math.Abs().")
    for target in offered:
        if target.startswith("horizontal-action."):
            print(f"{command} {target} --left-if 'CONDITION1' --right-if 'CONDITION2'")
    print(f"Number → {command} ID --value N")
    print(f"Custom → {command} ID --body 'C# statements with return'")


def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    listing = commands.add_parser("list")
    listing.add_argument("game", type=Path)
    listing.add_argument("mod", type=Path, nargs="?", default=Path("mod"))
    listing.add_argument("--number", type=int, help="Show only number targets that use this decimal value")
    movement = commands.add_parser("move")
    movement.add_argument("game", type=Path)
    movement.add_argument("mod", type=Path)
    movement.add_argument("direction", nargs="?", choices=["left", "right", "toward", "away"])
    movement.add_argument("--when")
    movement.add_argument("--target")
    movement.add_argument("--name")
    movement.set_defaults(left_if=None, right_if=None, value=None)
    new = commands.add_parser("new")
    new.add_argument("game", type=Path)
    new.add_argument("mod", type=Path)
    new.add_argument("target")
    new.add_argument("--name")
    new.add_argument("--left-if")
    new.add_argument("--right-if")
    rule = new.add_mutually_exclusive_group()
    rule.add_argument("--value", type=int)
    rule.add_argument("--body", help="C# statements inside the method, including return")
    args = parser.parse_args()
    offered = targets(args.game)
    if args.command == "move":
        move(args, offered)
        return
    if args.command == "new":
        create(args, offered)
        return
    if args.number is not None:
        list_numbers(args.game, offered, args.mod, args.number)
        return
    list_targets(args.game, offered, args.mod)


if __name__ == "__main__":
    main()
