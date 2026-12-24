# Typed rules

`mod.py list game mod` prints the targets this game offers. Each target is one place where
the game makes a decision or uses a number. A mod replaces that one decision or number.

| ID starts with | What you change | Return this to keep the game's own choice |
|---|---|---|
| amount | a number added or subtracted | `original` |
| pair | a number loaded into two fields | `original` |
| horizontal-action | an actor's left or right choice | `choice.Original` |
| horizontal | whether a sideways move is allowed | `true` |
| cell | whether a step into a cell is allowed | `true` |

## Movement choices

Run `python3 TOOLS/scripts/mod.py move game mod` with nothing else. It prints rows like

    Frame Slot Entry Other Result dx dy
    976 1 11,12 10,12 DecreaseX 1 0

`Entry` is the actor that moves. `Other` is the position it compares with; `move` says
when it is the same for every actor, which usually means the player. `dx = Entry.X - Other.X`
and `dy = Entry.Y - Other.Y`, in the units the tool prints. `DecreaseX` moves left and
`IncreaseX` moves right.

Then run the printed command with a DIRECTION and a CONDITION:

- `toward` turns the actor toward Other. `away` turns it away from Other.
  Both leave the actor's own choice alone when dx is 0, and `away` keeps an actor that is
  already moving away.
- `left` and `right` force one direction.
- CONDITION is one C# test. When it is false the actor keeps its own choice.

Turn the words of the request into the test:

| Request says | Test |
|---|---|
| same row, floor or level | `dy == 0` |
| within N cells | `Math.Abs(dx) <= N` |
| near, nearby, close (no number given) | `Math.Abs(dx) <= 3`. Say the number in the report |
| left of Other | `dx < 0` |
| right of Other | `dx > 0` |
| above Other (smaller Y) | `dy < 0` |
| below Other | `dy > 0` |
| only one actor | `choice.Slot == N` |

Join tests with `&&`. "Near" never means `dx == 0`; that is standing on the same cell.
After writing the mod, `move` prints which observed choices change. Read that list before
testing. If it changes none, or changes rows the request excludes, run `move` again with the
same mod folder and a better condition. It replaces the generated files.
If several horizontal targets exist, add `--target ID`.

## Numbers and custom rules

`python3 TOOLS/scripts/mod.py new game mod ID --value 8` makes the number 8 (decimal).
Check every place that uses it.

`--body` takes C# statements, including the return, for example

```sh
--body 'if (original == 3) { return 4; } return original;'
```

`choice.Entry` and `choice.Other` each have X and Y. `choice.Slot` is the actor index.
`choice.Original` is `HorizontalAction.DecreaseX` or `HorizontalAction.IncreaseX`.
A blocked action may leave the position unchanged.

Then test with `trial.py` as [start](start.md) says. [Read trial output](verification.md) ·
[Package and undo](mods.md)
