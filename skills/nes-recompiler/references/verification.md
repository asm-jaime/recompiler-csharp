# Read trial output

`trial.py` uses frame count from map.txt and gameplay-input.txt when present.
Override with `--frames N --input FILE`. Input line `1=80` holds Right. `20=00` releases.

| Output | Check |
|---|---|
| Action table | Each column is output for one possible input. Match your predictions. |
| RAM | First changed frame and value. Check actual write. |
| pixels.bin | First visible frame. May be later. |
| events.log | First different line. Compare cycle and event separately. |
| audio.pcm | First different 16-bit sample. |
| undo OK | Five files match. ROM unchanged. |

Changes alone prove nothing about the rule. Check one expected change and one unchanged case.
Earlier change → wrong condition, units or slot. No change → check trace, target and load errors.
No movement → check veto, next write and offset inside cell.

```sh
python3 S/inspect_game.py diff RUN/before RUN/changed FRAME
python3 S/inspect_game.py scan RUN/before RUN/changed FIRST LAST --output NEW.json
python3 S/inspect_game.py compare RUN/before RUN/restored --expect same
```

Recheck any pair without building

    python3 S/proof.py compare RUN/before RUN/changed --change pixels --keep audio --ram FRAME:ADDR:OLD:NEW
    python3 S/proof.py events RUN/changed FIRST LAST LOW HIGH

Frame decimal. Address range and bytes hex. Use full recordings from frame 1.
Use `--no-mods` to bypass DLLs. `--original` also skips external art and data edits.
Both run compiled source. Keep clean build.
