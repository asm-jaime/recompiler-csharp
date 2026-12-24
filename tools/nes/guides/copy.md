# Private copy

Use fresh sibling paths. Game includes rom.nes. Pick one command.

```sh
python3 S/edit.py copy game scratch/edit
python3 S/edit.py copy game scratch/edit --table PRG:OLD:NEW
python3 S/edit.py copy game scratch/edit --tiles scratch/tiles.txt
```

Table = hex offset and two hex bytes. Repeat triples after one flag.
Needs traced data, matching old byte, no known code overlap. Check all readers.
Source → change one live member in scratch/edit. Preserve reads, writes, flags, cycles and other paths.
Use edited project for play. Keep diff private. Undo → switch to original game.

## Check

Review both projects. With test approval run

```sh
python3 S/check.py game scratch/edit scratch/run --frames N --change pixels --keep audio --approve-test
```

Default input game/gameplay-input.txt if present. Override `--input FILE`.
Replace file lists as needed. Names `pixels ram events audio frames`.
Add `--ram FRAME:ADDR:OLD:NEW FRAME:OTHER:OLD:OLD`. Hex except frame.
Other input → fresh output, replace change and keep flags with `--same` if all must match.
Builds clean, edited, clean again. DLLs off. Five files must match on return.
Inspect exact effect in before/ and changed/. [Proof](verification.md).
