# Find the decision

Read `map.txt` and `editing.txt` in the game folder. Check how many frames the trace covers and whether the relevant event actually happened. `phases.tsv` groups consecutive frames by methods reached. `input.tsv` compares one extra held button against the recorded inputs. `objects.tsv` shows indexed loops. Use `sprites.tsv` to trace an OAM coordinate back through a buffer. An input response may be a drawing copy, timer or menu change. Verify it at a second moment.

## Follow one byte

1. Look up the candidate in `fields.tsv`. Read `WritersPRG` as hexadecimal physical offsets with decimal counts. Separate initialization from repeated updates. Match the offset to `instructions.tsv`, then open the file and line in `Source`. If edits shifted the line, locate the method and case by address. Check `routines.tsv` for its observed roles.
2. Replay the original input, watch this RAM byte across a short window and inspect X, Y and the value written. Stop before the writer and read the related fields. Example commands below use illustrative addresses. Replace them and the inputs with the measured ones.
3. Check where the value came from and which instruction consumes it. Change one thing and verify the first changed frame. Run the generated facts again. A changed fact is a lead to investigate. Verify the intended visible result and a case that should stay unchanged.

```sh
dotnet build Game.csproj -c Release
dotnet bin/Release/net10.0/Game.dll rom.nes --record watch 200 100=08 110=00 --frames 130-140 --watch-write 0311 --original
dotnet bin/Release/net10.0/Game.dll rom.nes --record stop 200 100=08 110=00 --frames 135-140 --break 00049 --ram 0300-0311 --original
dotnet run -c Release --project Facts -- rom.nes
```

For example, if the operand is `$0310,X`, X=01 selects `$0311`. Check another iteration with X=00 before deciding where to intervene. A hook just before a store can replace A. A later load can overwrite A. For a conditional branch, look for the comparison that sets its flags. Register changes alone leave status flags intact.

For a mod, append the game build directory containing `trusted-mods.txt` and `mods/` to the facts command. The default skips gameplay DLLs. Compare the same recording after undo.

## Lookups from the skill directory

```sh
python3 scripts/inspect_game.py diff "/path/to/before" "/path/to/after" 150
python3 scripts/inspect_game.py ram "/path/to/game" 0002
python3 scripts/inspect_game.py prg "/path/to/game" 00002
```

- `diff` reports hexadecimal addresses and decimal byte pairs from one 1-based frame. A timer, drawing buffer or duplicate for another player can correlate with a change. Verify the candidate in a second situation.
- `ram` finds observed writers and readers, including indexed, indirect and mirrored accesses. Older or static output falls back to direct operands. An empty result cannot rule out accesses on another path.
- `prg` takes a hexadecimal physical opcode or data offset. Inspect instructions, incoming and outgoing transfers, and table rows. Follow ReaderPRG values to the consuming code. AlsoInstructionByte warns that code and data overlap. The same CPU address can select different banks. A physical offset can also run at multiple mirrored addresses. Use pc inside a callback if only one mirror should change.

A trace covers its observed path. Static entries alone give no execution counts. Unresolved candidates can be data. Preserve Dispatch, Unresolved, operand checks and cycle order. Keep named methods out of mod identity. For a source-only change, save a reversible diff, rebuild and undo it explicitly before baseline comparisons.
