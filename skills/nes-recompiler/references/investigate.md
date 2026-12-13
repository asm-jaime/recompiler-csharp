# Find the decision

Record two runs with one deliberate difference. Pick a frame immediately before and after the event. Compare 2 KiB of RAM at each boundary. Run these examples from the skill folder with real paths. The numbers illustrate a synthetic game.

```sh
python3 scripts/inspect_game.py diff "/path/to/before" "/path/to/after" 150
python3 scripts/inspect_game.py ram "/path/to/game" 0002
python3 scripts/inspect_game.py prg "/path/to/game" 00002
```

- `diff` reports hexadecimal addresses and decimal byte pairs from one 1-based frame. A timer, drawing buffer or duplicate for another player can correlate with a change. Verify the candidate in a second situation.
- `ram` finds direct zero-page and absolute operands in instructions.tsv, including mirrors. Read Operation to distinguish a load, store or read-modify-write. Indexed, indirect and implicit accesses need separate tracing. For a table of actors, use the base address and verify X or Y on a disposable instrumented run.
- `prg` takes a hexadecimal physical opcode or data offset. Inspect instructions, incoming and outgoing transfers, and table rows. Follow ReaderPRG values to the consuming code. AlsoInstructionByte warns that code and data overlap. The same CPU address can select different banks. A physical offset can also run at multiple mirrored addresses. Use pc inside a callback if only one mirror should change.

Use Method to locate a routine in Recompiled/Routines, Reset.cs or Interrupts.cs. Check the operation that produces a decision and the next instruction that consumes it. A hook just before a store can replace the value in A. A hook before a load may immediately lose a changed A. Changing a register leaves status flags intact. For a branch, intervene before the comparison that sets the flags.

A trace covers its observed path. Static entries alone give no execution counts. Unresolved candidates can be data. Preserve Dispatch, Unresolved, operand checks and cycle order. Keep named methods out of mod identity. For a source-only change, save a reversible diff, rebuild and undo it explicitly before baseline comparisons.
