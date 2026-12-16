import argparse
import csv
from pathlib import Path
import shutil
import subprocess

from inspect_game import find_dotnet


def sample(game):
    groups = {}
    with (game / "choices.tsv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            keys = ("Index", "EntryX", "EntryY", "OtherX", "OtherY")
            if not all(row.get(key, "").isdigit() for key in keys):
                continue
            slot, x, y, other_x, other_y = [int(row[key]) for key in keys]
            side = (x > other_x) - (x < other_x)
            group = groups.setdefault((side, y == other_y), [])
            point = (slot, x, y, other_x, other_y)
            group.append((abs(x - other_x), point, row.get("Frame", "?"), row.get("PossibleEffect", "?")))
    for group in groups.values():
        for _, point, frame, result in dict.fromkeys((min(group), max(group))):
            yield point, frame, result


def show(game, dll, out, settings=""):
    points = [",".join(map(str, point)) for point, _, _ in sample(game)]
    if not points:
        print("No complete position samples in choices.tsv.")
        return
    out.mkdir()
    shutil.copy(game / "Contracts/Retro.Modding.dll", out)
    shutil.copy(dll, out / "Selected.dll")
    shutil.copy(Path(__file__).resolve().parents[1] / "templates/Actions.cs", out)
    project = out / "Table.csproj"
    project.write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Retro.Modding" HintPath="Retro.Modding.dll" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    find_dotnet()
    subprocess.run(["dotnet", "run", "--project", project, "--", str((out / "Selected.dll").resolve()),
                    settings, *points], check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("game", type=Path)
    parser.add_argument("dll", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("--approve-test", action="store_true", required=True)
    options = parser.parse_args()
    show(options.game, options.dll, options.out)
