# Typed rules

New sibling mod folder. Choose from printed targets.

    python3 S/mod.py list game mod
    python3 S/mod.py new game mod ID --value N

Horizontal choice → `python3 S/mod.py move game mod`. Fill printed command.
Review source and JSON. With approval run

    python3 S/trial.py game mod scratch/run --approve-test

[Check](verification.md) · [Package and undo](mods.md)

| ID starts with | Change | Keep |
|---|---|---|
| amount | add or subtract step | original |
| pair | one load, two fields | original |
| horizontal-action | action before movement | choice.Original |
| horizontal | false holds X | true |
| cell | false blocks allowed step | true |

`move` picks the only horizontal action. Multiple IDs → add `--target ID`.
Toward and away keep the original at equal X. Left and right set a fixed direction.

Custom rule → `python3 S/mod.py new game mod ID --body '...'`
`--value 8` sets a number to 8. Decimal. Check all uses.
`--body` takes C# statements. Include return. Example for an amount

```sh
--body 'if (original == 3) { return 4; } return original;'
```

`choice.Entry` and `choice.Other` each have X and Y.
`choice.Slot` is the current index.
`choice.Original` is HorizontalAction.DecreaseX or HorizontalAction.IncreaseX.
Keep correct actions. A blocked action may leave position unchanged.
