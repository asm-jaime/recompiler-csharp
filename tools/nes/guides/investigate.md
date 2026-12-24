# Find moving slots

Reviewed game and test approval → choose a moving window. Y for vertical. X for horizontal.

    python3 S/actors.py game scratch/base FIRST LAST Y --approve-test

New folder → records through LAST with gameplay-input.txt if present. Existing recording → reads only.
Compare X and Y. Equal tracks can belong to different slots. Check a second window.
No match → shorten window or follow buffer writes. Coordinates can be scaled or delayed.
Take ram HEX → `python3 S/flow.py game HEX`. See writer, nearby reads, their writers and tables.
Static hints only. Up to eight prior rows in method. Index may change. Branches can hide reads.
Check `python3 S/find.py game ram HEX`. Watch its writer.

## Find one write

Start with `map.txt`. Trace must reach event.
Use two runs. Change one button. Same ROM, length, build.
`S` = tools/nes/scripts. `G` = built Game.dll. `N` = frame count.

```sh
dotnet build game/Game.csproj -c Release
dotnet G game/rom.nes --record scratch/a N --no-mods
dotnet G game/rom.nes --record scratch/b N 1=80 --no-mods
python3 S/inspect_game.py scan scratch/a scratch/b FIRST LAST
python3 S/inspect_game.py ram game ADDRESS
python3 S/inspect_game.py prg game OFFSET
```

Keep the same Start sequence via `--input FILE` on both runs. Pulse after play begins.
Try idle, Left and Right. 40 = Left. 80 = Right. Use input that reaches event. Frames start at 1.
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
[Map](map.md) the watched PRG and CPU. Check actual write and next use.
Player → input response, coarse and fine position, later sprite copy.
NPC → objects.tsv, movement.tsv, drawing.tsv if present. Match slot across frames.
Check signed speed, carry, collision threshold and cell rollover. Preserve shared paths.
A faster actor can change later decisions. Check first divergence before contact.
[Copy](copy.md) · [DLL](mods.md)
