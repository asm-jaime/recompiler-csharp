import argparse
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
    for condition, result in ((left, "DecreaseX"), (right, "IncreaseX")):
        if condition is not None:
            lines.extend([f"if ({condition})", "{", f"    return HorizontalAction.{result};", "}"])
    return "\n".join([*lines, "return choice.Original;"])


def preview(game, mod, actions):
    command = shlex.join(["python3", str(Path(__file__).resolve()), "move", str(game), str(mod)])
    if len(actions) > 1:
        command += " --target ID"
    print("Entry moves. Other = reference. dx = Entry.X - Other.X. dy = Entry.Y - Other.Y.")
    if any((game / "Rules").glob("*/ActionStep.cs")):
        print("Units = cells.")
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
        "toward": ("dx > 0", "dx < 0", args.when),
        "away": ("dx < 0", "dx > 0", args.when),
    }[args.direction]
    args.body = direction_rule(*conditions)
    create(args, offered)


def create(args, offered):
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
    if folder.exists() and (not folder.is_dir() or any(folder.iterdir())):
        raise SystemExit("Choose a new or empty mod folder.")
    name = args.name or folder.name
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", name):
        raise SystemExit("Use --name with a letter, then letters, digits or underscores.")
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
    print("Review Gameplay.cs. With test approval run")
    print(f'python3 "{Path(__file__).with_name("trial.py")}" "{args.game}" "{folder}" scratch/run1 --approve-test')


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
    list_targets(args.game, offered, args.mod)


if __name__ == "__main__":
    main()
