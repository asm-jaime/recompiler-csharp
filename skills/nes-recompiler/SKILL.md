---
name: nes-recompiler
description: Turn a supplied NES, Famicom or Dendy image into a C# game. Build and test DLL mods. Find rules. Edit tiles or colors.
---

# NES mod

Keep ROM private. Game stays clean.
S = skill scripts folder. Use real paths. Empty mod folder.

## Pick one

| Request | First command | Next |
|---|---|---|
| Move or turn | `python3 S/mod.py move game mod` | Copy printed command. Fill DIRECTION and CONDITION. |
| Number | `python3 S/mod.py list game mod` | `python3 S/mod.py new game mod ID --value N` |

Predict two rows. `frame / slot / old / want / next write`. One change. One keep.
Run next command. Script writes code. Skip manual edits.
Other rule → [fields](references/rules.md). No match → [trace](references/investigate.md).

## Test

Review Gameplay.cs and JSON. DLL has full access. Need test approval.
`python3 S/trial.py game mod scratch/run1 --approve-test`

Script builds ZIP. Runs clean, mod, undo. Checks 5 files.
Error or wrong row → fail. Fix. Retry in run2.
Report ZIP, first change, kept case, undo. Disable → move DLL + JSON out of mods/. Restart.

[Results](references/verification.md) · [Example](references/example.md) · [ROM only](references/generate.md) · [Art](references/graphics.md)
