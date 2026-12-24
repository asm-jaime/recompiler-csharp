# Follow one value

`map.txt` = trace. `editing.txt` = commands. Trace can miss paths.
`python3 S/find.py game` + one query. More → `--start 16`.

| Query | Read result |
|---|---|
| value HEX | table bytes with this value. Check readers. |
| table PRG | data file, code overlap, read sites |
| ram HEX | state → writers and readers |
| code PRG | physical offset → CPU, C# line, rule, RAM, transfers, tables |
| code PRG --cpu PC | match watched case in mapped bank |

CPU = live address. PRG = physical program offset. Keep both.
Transfers, fields and readers use PRG. Confirm bank on live input.
`instructions.tsv` → Source. `recovery.tsv` → Binding. `Rules/README.txt` → callable members.
`Recompiled/` runs timing and memory. `Recompiled/Data/` feeds table reads.
`Rules/` builds with game. `Gameplay/` builds separately. `Decisions.cs` explains.
`Recompiled/Unresolved/` can run. Many candidate starts overlap. Require [live hit](investigate.md).
No match → trace input that reaches event. Use fresh folder.
