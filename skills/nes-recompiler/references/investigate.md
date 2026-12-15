# Find one write

Start with `map.txt`. Trace must reach event.
Use two runs. Change one button. Same ROM, length, build.
`S` = skill scripts. `G` = built Game.dll. `N` = frame count.

```sh
dotnet build game/Game.csproj -c Release
dotnet G game/rom.nes --record scratch/a N --no-mods
dotnet G game/rom.nes --record scratch/b N 1=80 --no-mods
python3 S/inspect_game.py scan scratch/a scratch/b FIRST LAST
python3 S/inspect_game.py ram game ADDRESS
python3 S/inspect_game.py prg game OFFSET
```

80 = Right. Use input that reaches event. Frames start at 1.
RAM and physical PRG offsets use hex. Counts and byte pairs use decimal.
`matches_previous` = same values one frame late in both runs. Possible copy.
`fields.tsv` → WritersPRG → `instructions.tsv` → Source. Check PC and bank.
Empty → check input and window. Static maps miss indexed writes.

Add to a replay when supported by `editing.txt`

- `--frames FIRST-LAST --watch-write ADDRESS` → writer and registers
- `--frames FIRST-LAST --break OFFSET --ram LOW-HIGH` → stop before opcode
- `--coverage scratch/hits.tsv` → rules actually called

Break ends run. Use full runs for proof.
`Facts` present → `dotnet run -c Release --project game/Facts -- game/rom.nes` checks original trace.
No typed match → [legacy DLL](mods.md).
