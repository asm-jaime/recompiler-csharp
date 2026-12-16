---
name: nes-recompiler
description: Recompile a supplied NES, Famicom or Dendy image. Trace game code and data. Mod players, enemies, bosses, rules, music, colors or tiles. Test changes and undo.
---

# NES mod

Keep ROM private. Keep game clean. S = this skill's scripts folder.
ROM only → [generate](references/generate.md). Have game → `python3 S/find.py game`.

## Find

Follow [the motion example](references/example-motion.md) to make one enemy type rise twice as fast.

Pick one event and one case to keep. Use short queries. Avoid whole TSV files.
Motion → with test approval run [slot search](references/investigate.md). Pick moving frames. X or Y.

    python3 S/actors.py game scratch/base FIRST LAST Y --approve-test
    python3 S/flow.py game RAM

Check live writer. A rule name alone cannot identify an actor.
Use `python3 S/find.py game QUERY`. Hex bytes and addresses. Decimal frames and slots.

| Want | QUERY | Follow |
|---|---|---|
| Actor or motion | button Right · slot N · ram HEX | [trace](references/investigate.md) |
| Data or logic | value HEX · table PRG · code PRG | [map](references/map.md) |
| Sound | sound | [music](references/music.md) |
| Art or color | tile SOURCE | [graphics](references/graphics.md) |

## Change one thing

- Separate DLL → `python3 S/mod.py list game`. Offered ID → [rules](references/rules.md). Other hook → [mods](references/mods.md).
- Source, data, art → [copy and check](references/copy.md). Build only reviewed code.
- Before edit write two rows. `frame / actor / old → wanted`. One change. One keep.

## Prove

Replay same input. Check both rows. Replay clean again.
Report file, first effect, control, undo and gaps. Missing evidence → say unverified.
[Proof](references/verification.md) · [DLL example](references/example.md)
