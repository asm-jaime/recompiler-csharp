# Color step · 3 → 4

Empty folder. Bash. Set `skill` and `cli` to absolute paths.
Review generated files. Last command needs test approval.

```sh
S="$skill/scripts"
python3 "$S/make_fixture.py"
"$cli" pulse.nes pulse --trace 6
cp pulse.nes pulse/rom.nes
python3 "$S/mod.py" list pulse
python3 "$S/mod.py" new pulse kit/Extra amount.ram-50.u8.add-3/1 --value 4
python3 "$S/trial.py" pulse kit/Extra check --approve-test
```

| Check | Expected |
|---|---|
| Frame 1 | same |
| RAM 0050 at frame 2 | 03 → 04 |
| First changed pixel | frame 2 |
| RAM 0051 clock | 0 to 5 both runs |
| Undo | five files identical |
| ZIP | kit/Extra/artifacts/Extra.zip |
