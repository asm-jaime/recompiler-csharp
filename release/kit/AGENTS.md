# NES Mod Kit

This folder is a kit for modding an NES game. For any request to change, mod,
trace, play or test the game, read skills/nes-recompiler/SKILL.md first and
follow it. In that file, SKILL means the skills/nes-recompiler folder in this
kit. Use its full path.

- game/ holds the user's game as C#. If it is missing, run `python3 start.py`
  (Windows: `py -3 start.py`). It needs one .nes file in rom/.
- Leave game/ unchanged. The skill tests every change in copies.
- Create each mod in a new, empty folder in this kit, such as mod-lives/.
- The converter is cli/nes-recompile (cli/nes-recompile.exe on Windows).
- When a mod ZIP passes its trial, tell the user to install it with
  `python3 start.py install PATH/TO/MOD.zip`. For a changed copy of the game,
  tell the user to play it with `python3 start.py play FOLDER`.
