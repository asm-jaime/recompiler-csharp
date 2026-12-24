# Example: change one value in a game table

Request: "The speed pattern goes 1, 2, 3, 4. Make the 2 a 6. Keep the other steps and the timer."

Use this path when the request names a value the game reads from its data: a color, a
speed step, a damage amount, a note. The game is not changed. You edit a private copy and
the check compares it with the original.

Work in an empty folder with Bash. Set `skill` to the tools/nes folder and `cli` to the
nes-recompile path. The last command needs approval to build and run the copy.

```sh
S="$skill/scripts"
python3 "$S/make_fixture.py" table
"$cli" steps.nes steps --trace 8
cp steps.nes steps/rom.nes
python3 "$S/find.py" steps value 02
```

The fixture game reads its speed from a four-byte table. `find.py GAME value HEX` lists
table bytes that hold the value and the code that reads them:

```text
table 00101 Table_00100 value=02 readers=00014 also instruction=False
```

Take the physical offset `00101`. `also instruction=False` means the byte is data, not code,
so it is safe to edit. If several tables hold the value, run `find.py GAME table OFFSET` on
each one and keep the one whose reader handles the thing in the request.

```sh
python3 "$S/edit.py" copy steps faster --table 00101:02:06
```

```text
00101:02:06 Table_00100 readers 00014
Private copy faster
```

The format is `OFFSET:OLD:NEW` in hexadecimal. The script refuses if the old byte does not
match, so a wrong offset cannot slip through. `faster` is a full private copy of the game.

```sh
python3 "$S/check.py" steps faster check --frames 8 --change ram --keep pixels audio --ram 2:0050:02:06 3:0050:03:03 --approve-test
```

```text
undo OK. Returned to clean project. Five files identical.
RAM OK 2:0050:02:06
RAM OK 3:0050:03:03
RESULT: changed. Undo exact.
```

`--ram FRAME:ADDRESS:OLD:NEW` states what you expect. Frame 2 reads the edited entry, so
RAM 0050 goes from 02 to 06. Frame 3 reads the next entry, which must stay 03. Write one
line for the change and one for a value that must stay the same.

Undo: play the original `steps` folder again, or delete `faster`. The original game folder
was never changed.
